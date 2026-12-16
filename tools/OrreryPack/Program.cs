// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using CosineKitty;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO.Compression;
using Zakfo.Unphased.Core;

// Generate the offline playback tables in the same frame used by ReferenceHost.
// Store the Moon relative to Earth to preserve precision at lunar distances.
if (args.Length != 2) throw new ArgumentException("Supply a sample folder and the Orrery asset directory.");
Directory.CreateDirectory(args[0]);
foreach (var (body, days) in new Dictionary<Body, int> {
    [Body.Mercury] = 2, [Body.Venus] = 4, [Body.Earth] = 4, [Body.Mars] = 8,
    [Body.Jupiter] = 16, [Body.Saturn] = 32, [Body.Uranus] = 32, [Body.Neptune] = 32,
    [Body.Moon] = 1
}) {
    string path = Path.Combine(args[0], body.ToString());
    using var file = new BinaryWriter(File.Create(path + ".bin"));
    var start = OrreryEphemeris.Start;
    int count = 0;
    for (var instant = start; ; instant = instant.AddDays(days)) {
        if (instant > OrreryEphemeris.End) instant = OrreryEphemeris.End;
        var state = OrreryEphemeris.GetState(body, instant).Value;
        if (body == Body.Moon) {
            var earth = OrreryEphemeris.GetState(Body.Earth, instant).Value;
            state = new(state.Position + earth.Position * -1, state.Velocity + earth.Velocity * -1);
        }
        foreach (var vector in new[] { state.Position, state.Velocity }) {
            file.Write((float)vector.X);
            file.Write((float)vector.Y);
            file.Write((float)vector.Z);
        }
        count++;
        if (instant == OrreryEphemeris.End) break;
    }
    File.WriteAllText(path + ".json", JsonSerializer.Serialize(new {
        name = body.ToString(), center = body == Body.Moon ? 399 : 10,
        start = "1900-01-01", hours = days * 24, count, end = OrreryEphemeris.End.ToUnixTimeMilliseconds(), source = "Astronomy Engine 2.1.19"
    }));
}

// Horizons records are frozen in the distributed pack. Reuse those sections
// when rebuilding Core positions so the build never needs a live data service.
var indexPath = Path.Combine(args[1], "catalogue.json");
var packPath = Path.Combine(args[1], "states.bin");
var catalogue = JsonNode.Parse(File.ReadAllText(indexPath))!.AsObject();
var series = catalogue["series"]!.AsObject();
var planes = new byte[catalogue["bytes"]!.GetValue<int>()];
using (var compressed = new GZipStream(File.OpenRead(packPath), CompressionMode.Decompress))
    compressed.ReadExactly(planes);
using var data = new MemoryStream();
foreach (var (name, value) in series.ToArray()) {
    var entry = value!.AsObject();
    int offset = (int)data.Length / sizeof(float);
    if (entry.ContainsKey("target")) {
        int first = entry["offset"]!.GetValue<int>() / 6;
        int count = entry["count"]!.GetValue<int>();
        for (int i = first; i < first + count; i++)
            for (int plane = 0; plane < 24; plane++)
                data.WriteByte(planes[plane * (planes.Length / 24) + i]);
    } else {
        var path = Path.Combine(args[0], name);
        data.Write(File.ReadAllBytes(path + ".bin"));
        entry = JsonNode.Parse(File.ReadAllText(path + ".json"))!.AsObject();
        entry.Remove("name");
        series[name] = entry;
    }
    entry["offset"] = offset;
}
var bytes = data.ToArray();
var transposed = new byte[bytes.Length];
for (int i = 0; i < bytes.Length; i++)
    transposed[(i % 24) * (bytes.Length / 24) + i / 24] = bytes[i];
catalogue["bytes"] = bytes.Length;
using (var output = new GZipStream(File.Create(packPath + ".tmp"), CompressionLevel.Optimal))
    output.Write(transposed);
File.WriteAllText(indexPath + ".tmp", catalogue.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
File.Move(packPath + ".tmp", packPath, true);
File.Move(indexPath + ".tmp", indexPath, true);
