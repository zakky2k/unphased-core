// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Numerics;
using System.Text.Json;
using OpenTK.Graphics.OpenGL4;
using SkiaSharp;
using J = System.Text.Json.JsonElement;

sealed partial class Gpu {
    record Part(int Vao, int Count, int Texture, int Normal, float Metal, float Roughness, float NormalScale, bool BothSides, Vector3 Tint);
    record Model(List<Part> Parts, Vector3 Center, float Radius);
    readonly Dictionary<string, Model> models = new();
    int program;
    static Vector3 Vec(J v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());
    static int Number(J v, string key, int fallback = 0) => v.TryGetProperty(key, out var n) ? n.GetInt32() : fallback;

    // Restricted to the three bundled GLB families. No external URI resolution.
    Model Load(string name) {
        var span = offsets.GetProperty(name);
        var bytes = assets.AsSpan(span[0].GetInt32(), span[1].GetInt32()).ToArray();
        int len = BitConverter.ToInt32(bytes, 12), bin = len + 28;
        var root = JsonSerializer.Deserialize<J>(bytes.AsSpan(20, len));
        var parts = new List<Part>();
        Vector3 min = new(float.PositiveInfinity), max = new(float.NegativeInfinity);
        int Offset(J block) => checked(bin + Number(block, "byteOffset"));
        void Visit(int index, Matrix4x4 parent) {
            var n = root.GetProperty("nodes")[index];
            var m = Matrix4x4.Identity;
            if (n.TryGetProperty("scale", out var s)) m *= Matrix4x4.CreateScale(Vec(s));
            if (n.TryGetProperty("rotation", out var r)) m *= Matrix4x4.CreateFromQuaternion(new Quaternion(Vec(r), r[3].GetSingle()));
            if (n.TryGetProperty("translation", out var t)) m *= Matrix4x4.CreateTranslation(Vec(t));
            m *= parent;
            if (n.TryGetProperty("children", out var children)) foreach (var child in children.EnumerateArray()) Visit(child.GetInt32(), m);
            if (!n.TryGetProperty("mesh", out var mesh)) return;
            foreach (var prim in root.GetProperty("meshes")[mesh.GetInt32()].GetProperty("primitives").EnumerateArray()) {
                // Match Three.js Box3.setFromObject, including invisible root nodes and
                // the transformed accessor box rather than just indexed vertices.
                var position = root.GetProperty("accessors")[prim.GetProperty("attributes").GetProperty("POSITION").GetInt32()];
                var lo = Vec(position.GetProperty("min"));
                var hi = Vec(position.GetProperty("max"));
                for (int corner = 0; corner < 8; corner++) {
                    var point = Vector3.Transform(new Vector3((corner&1)==0 ? lo.X : hi.X,
                        (corner&2)==0 ? lo.Y : hi.Y, (corner&4)==0 ? lo.Z : hi.Z), m);
                    min = Vector3.Min(min, point); max = Vector3.Max(max, point);
                }
                var mat = root.GetProperty("materials")[Number(prim, "material")].GetProperty("pbrMetallicRoughness");
                Vector3 tint = Vector3.One;
                if (mat.TryGetProperty("baseColorFactor", out var color)) {
                    if (color[3].GetSingle() == 0) continue;
                    tint = Vec(color);
                }
                int GetTexture(JsonElement textureInfo) {
                    var src = root.GetProperty("textures")[Number(textureInfo, "index")];
                    var image = root.GetProperty("images")[Number(src, "source")];
                    var block = root.GetProperty("bufferViews")[Number(image, "bufferView")];
                    using var bmp = SKBitmap.Decode(bytes.AsSpan(Offset(block), Number(block, "byteLength")).ToArray());
                    using var rgba = bmp.Copy(SKColorType.Rgba8888);
                    return Texture(rgba.Width, rgba.Height, rgba.Bytes);
                }
                (int start, int count, int stride) Access(int id, int type, int stride) {
                    var a = root.GetProperty("accessors")[id];
                    if (Number(a, "componentType") != type) throw new InvalidDataException();
                    var v = root.GetProperty("bufferViews")[Number(a, "bufferView")];
                    return (Offset(v) + Number(a, "byteOffset"), Number(a, "count"), Number(v, "byteStride", stride));
                }
                int texture = mat.TryGetProperty("baseColorTexture", out var info) ? GetTexture(info) : 0;
                var material = root.GetProperty("materials")[Number(prim, "material")];
                int normal = material.TryGetProperty("normalTexture", out var nm) ? GetTexture(nm) : 0;
                float metal = mat.TryGetProperty("metallicFactor", out var factor) ? factor.GetSingle() : 1;
                var attr = prim.GetProperty("attributes");
                var ix = Access(Number(prim, "indices"), 5123, 2);
                var vertices = new float[ix.count * 8];
                foreach (var (key, slot) in new[] { ("POSITION", 0), ("NORMAL", 3), ("TEXCOORD_0", 6) }) {
                    if (!attr.TryGetProperty(key, out var id)) continue;
                    var a = Access(id.GetInt32(), 5126, slot == 6 ? 8 : 12);
                    for (int i = 0; i < ix.count; i++) {
                        int j = BitConverter.ToUInt16(bytes, ix.start + ix.stride * i);
                        if (j >= a.count) throw new InvalidDataException();
                        int at = a.start + j * a.stride;
                        Vector3 v = new(BitConverter.ToSingle(bytes, at), BitConverter.ToSingle(bytes, at + 4), slot == 6 ? 0 : BitConverter.ToSingle(bytes, at + 8));
                        if (slot == 0) v = Vector3.Transform(v, m);
                        if (slot == 3) v = Vector3.Normalize(Vector3.TransformNormal(v, m));
                        vertices[i * 8 + slot] = v.X; vertices[i * 8 + slot + 1] = v.Y;
                        if (slot != 6) vertices[i * 8 + slot + 2] = v.Z;
                    }
                }
                int idV = GL.GenVertexArray();
                GL.BindVertexArray(idV);
                GL.BindBuffer(BufferTarget.ArrayBuffer, GL.GenBuffer());
                GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * 4, vertices, BufferUsageHint.StaticDraw);
                for (int k = 0; k < 3; k++) {
                    GL.VertexAttribPointer(k, k == 2 ? 2 : 3, VertexAttribPointerType.Float, false, 32, k * 12);
                    GL.EnableVertexAttribArray(k);
                }
                float roughness = mat.TryGetProperty("roughnessFactor", out var rough) ? rough.GetSingle() : 1;
                float scale = normal != 0 && nm.TryGetProperty("scale", out var ns) ? ns.GetSingle() : 1;
                bool both = material.TryGetProperty("doubleSided", out var ds) && ds.GetBoolean();
                parts.Add(new(idV, ix.count, texture, normal, metal, roughness, scale, both, tint));
            }
        }
        foreach (var n in root.GetProperty("scenes")[0].GetProperty("nodes").EnumerateArray()) Visit(n.GetInt32(), Matrix4x4.Identity);
        return new(parts, (min + max) / 2, (max - min).Length() / 2);
    }
    void Ship(int tile, string name, int size, string json) {
        if (!models.TryGetValue(name, out var model)) models[name] = model = Load(name);
        if (program == 0) program = Link("""
            #version 330 core
            layout(location=0) in vec3 pos;
            layout(location=1) in vec3 normal;
            layout(location=2) in vec2 uv;
            uniform vec3 center, rightAxis, up, eye;
            uniform float radius;
            out vec3 n, point;
            out vec2 tex;
            void main(){
                vec3 p=(pos-center)/radius;
                gl_Position=vec4(dot(p,rightAxis)/1.12,dot(p,up)/1.12,-dot(p,eye)*.8,1.);
                n=normal; tex=uv; point=p;
            }
            """, """
            #version 330 core
            in vec3 n, point;
            in vec2 tex;
            uniform vec3 light, tint, eye;
            uniform sampler2D bump;
            uniform bool hasNormal;
            uniform float metal, roughness, normalScale;
            uniform sampler2D surface;
            uniform bool textured;
            out vec4 color;
            void main(){
                vec3 base=tint*(textured?pow(texture(surface,tex).rgb,vec3(2.2)):vec3(1));
                vec3 N=normalize(n)*(gl_FrontFacing?1.:-1.);
                if(hasNormal){
                    vec3 a=cross(dFdy(point),N), b=cross(N,dFdx(point));
                    vec3 T=a*dFdx(tex.x)+b*dFdy(tex.x), B=a*dFdx(tex.y)+b*dFdy(tex.y);
                    float k=inversesqrt(max(1.e-20,max(dot(T,T),dot(B,B))));
                    N=normalize(mat3(T*k,B*k,N)*((texture(bump,tex).rgb*2.-1.)*vec3(normalScale,normalScale,1.)));
                }
                float lit=max(0.,dot(N,light));
                vec3 hemi=mix(vec3(.127,.095,.068),vec3(.69,.78,1.),N.y*.5+.5);
                vec3 radiance=(1.-metal)*base*(1.25*hemi+2.45*vec3(1.,.91,.77)*lit)/3.14159;
                vec3 halfDir=normalize(light+eye);
                float nv=max(dot(N,eye),.0001), nh=max(dot(N,halfDir),0.);
                float a2=pow(max(roughness,.08),4.);
                float denom=nh*nh*(a2-1.)+1.;
                float distribution=a2/(3.14159265*denom*denom);
                float vis=.5/max(.0001,lit*sqrt(nv*nv*(1.-a2)+a2)+nv*sqrt(lit*lit*(1.-a2)+a2));
                vec3 f0=mix(vec3(.04),base,metal);
                vec3 fresnel=mix(f0,vec3(1),pow(1.-clamp(dot(eye,halfDir),0.,1.),5.));
                radiance+=2.45*vec3(1.,.91,.77)*lit*fresnel*distribution*vis;
                vec3 v=radiance/.6;
                vec3 mapped=(v*(v+.0245786)-.000090537)/(v*(.983729*v+.432951)+.238081);
                color=vec4(pow(clamp(mapped,0.,1.),vec3(1./2.2)),1);
            }
            """);
        var state = JsonSerializer.Deserialize<J>(json);
        Vector3 Dir(string k) { var v = Vec(state.GetProperty(k)); return new(v.X, v.Z, -v.Y); }
        var eye = Dir("view");
        var right = Vector3.Normalize(Vector3.Cross(Math.Abs(eye.Y) > .9999 ? Vector3.UnitZ : Vector3.UnitY, eye));
        GL.UseProgram(program);
        int supersample = size <= 256 ? 4 : 2;
        GL.Viewport(0, 0, size * supersample, size * supersample);
        GL.Enable(EnableCap.DepthTest);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        int U(string k) => GL.GetUniformLocation(program, k);
        void Set(string k, Vector3 v) => GL.Uniform3(U(k), v.X, v.Y, v.Z);
        Set("center", model.Center); Set("eye", eye); Set("rightAxis", right);
        Set("up", Vector3.Cross(eye, right)); Set("light", Dir("light"));
        GL.Uniform1(U("radius"), model.Radius);
        foreach (var part in model.Parts) {
            GL.BindVertexArray(part.Vao);
            GL.BindTexture(TextureTarget.Texture2D, part.Texture);
            GL.Uniform1(U("textured"), part.Texture != 0 ? 1 : 0);
            GL.ActiveTexture(TextureUnit.Texture1);
            GL.BindTexture(TextureTarget.Texture2D, part.Normal);
            GL.Uniform1(U("bump"), 1);
            GL.Uniform1(U("metal"), part.Metal);
            GL.Uniform1(U("roughness"), part.Roughness);
            GL.Uniform1(U("normalScale"), part.NormalScale);
            if (part.BothSides) GL.Disable(EnableCap.CullFace); else GL.Enable(EnableCap.CullFace);
            GL.Uniform1(U("hasNormal"), part.Normal != 0 ? 1 : 0);
            GL.ActiveTexture(TextureUnit.Texture0);
            Set("tint", part.Tint);
            GL.DrawArrays(PrimitiveType.Triangles, 0, part.Count);
        }
        GL.Disable(EnableCap.CullFace);
        Read(tile, size, supersample);
    }
}
