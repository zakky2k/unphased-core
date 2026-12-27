// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Numerics;
using System.Text.Json;
#if !WEBGPU
using OpenTK.Graphics.OpenGL4;
#endif
using SkiaSharp;
using J = System.Text.Json.JsonElement;

sealed partial class Gpu {
    record Part(int Vao, int Count, int Texture, int Normal, float Metal, float Roughness, float NormalScale, bool BothSides, Vector3 Tint);
    record Model(List<Part> Parts, Vector3 Center, float Radius);
    readonly Dictionary<string, Model> models = new();
#if !WEBGPU
    int program;
#endif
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
                bool both = material.TryGetProperty("doubleSided", out var ds) && ds.GetBoolean();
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
#if WEBGPU
                int idV = meshes.Count;
                meshes.Add(meshGpu(ctx, both ? 2 : 1, maps[texture], maps[normal], ix.count, vertices));
#else
                int idV = GL.GenVertexArray();
                GL.BindVertexArray(idV);
                GL.BindBuffer(BufferTarget.ArrayBuffer, GL.GenBuffer());
                GL.BufferData(BufferTarget.ArrayBuffer, vertices.Length * 4, vertices, BufferUsageHint.StaticDraw);
                for (int k = 0; k < 3; k++) {
                    GL.VertexAttribPointer(k, k == 2 ? 2 : 3, VertexAttribPointerType.Float, false, 32, k * 12);
                    GL.EnableVertexAttribArray(k);
                }
#endif
                float roughness = mat.TryGetProperty("roughnessFactor", out var rough) ? rough.GetSingle() : 1;
                float scale = normal != 0 && nm.TryGetProperty("scale", out var ns) ? ns.GetSingle() : 1;
                parts.Add(new(idV, ix.count, texture, normal, metal, roughness, scale, both, tint));
            }
        }
        foreach (var n in root.GetProperty("scenes")[0].GetProperty("nodes").EnumerateArray()) Visit(n.GetInt32(), Matrix4x4.Identity);
        return new(parts, (min + max) / 2, (max - min).Length() / 2);
    }
}
