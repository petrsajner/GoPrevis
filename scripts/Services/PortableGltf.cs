using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GoPrevis;

/// <summary>Packs local glTF buffers and images into standard GLB buffer views without rebuilding meshes or animations.</summary>
internal static class PortableGltf
{
    const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinaryChunk = 0x004E4942;
    const int MaxJsonBytes = 64 * 1024 * 1024;
    sealed record Container(JsonObject Document, long BinaryOffset, long BinaryLength, bool Binary);

    static Container ReadContainer(string path)
    {
        using var stream = File.OpenRead(path);
        if (Path.GetExtension(path).Equals(".gltf", StringComparison.OrdinalIgnoreCase))
        {
            if (stream.Length > MaxJsonBytes) throw new InvalidDataException("The glTF JSON exceeds 64 MiB.");
            return new(JsonNode.Parse(stream)?.AsObject() ?? throw new InvalidDataException("Empty glTF document."), 0, 0, false);
        }
        using var reader = new BinaryReader(stream, Encoding.UTF8, true);
        if (reader.ReadUInt32() != Magic || reader.ReadUInt32() != 2 || reader.ReadUInt32() != stream.Length)
            throw new InvalidDataException("The model is not a valid GLB 2.0 container.");
        uint length = reader.ReadUInt32();
        if (length > MaxJsonBytes || reader.ReadUInt32() != JsonChunk || length > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid GLB JSON chunk.");
        var document = JsonNode.Parse(reader.ReadBytes((int)length))?.AsObject() ?? throw new InvalidDataException("Empty GLB document.");
        if (stream.Position == stream.Length) return new(document, 0, 0, true);
        uint binLength = reader.ReadUInt32();
        if (reader.ReadUInt32() != BinaryChunk || binLength > stream.Length - stream.Position)
            throw new InvalidDataException("Invalid GLB binary chunk.");
        return new(document, stream.Position, binLength, true);
    }

    static IEnumerable<JsonObject> NestedObjects(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            yield return obj;
            foreach (var pair in obj)
                if (pair.Key != "extras") foreach (var child in NestedObjects(pair.Value)) yield return child;
        }
        else if (node is JsonArray list)
            foreach (var member in list) foreach (var child in NestedObjects(member)) yield return child;
    }

    static bool HasExternalUri(JsonObject root) => NestedObjects(root).Any(o =>
        o["uri"] is JsonValue v && v.TryGetValue<string>(out var uri) && !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase));

    public static void ValidatePortable(string path)
    {
        var container = ReadContainer(path);
        if (HasExternalUri(container.Document)) throw new InvalidDataException("An archived model references a file outside its GLB.");
    }

    static string Mime(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".webp" => "image/webp",
        ".ktx2" => "image/ktx2", ".dds" => "image/vnd-ms.dds", _ => "application/octet-stream"
    };

    static Stream OpenUri(string uri, string sourceDir, out string mime)
    {
        if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int comma = uri.IndexOf(',');
            if (comma < 0 || !uri[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The glTF data URI must use base64.");
            mime = uri[5..(comma-7)];
            return new MemoryStream(Convert.FromBase64String(uri[(comma+1)..]), false);
        }
        if (Uri.TryCreate(uri, UriKind.Absolute, out var address) && !address.IsFile)
            throw new InvalidDataException("A glTF dependency is remote. Download it and use a local file reference before archiving.");
        var path = address?.IsFile == true ? address.LocalPath : Uri.UnescapeDataString(uri);
        path = Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar), sourceDir);
        mime = Mime(path);
        return File.OpenRead(path);
    }

    static void Align(Stream stream)
    {
        while ((stream.Length & 3) != 0) stream.WriteByte(0);
    }

    static void CopyBytes(Stream source, Stream target, long count)
    {
        var buffer = new byte[64 * 1024];
        while (count > 0)
        {
            int read = source.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
            if (read == 0) throw new EndOfStreamException("An external glTF buffer is shorter than declared.");
            target.Write(buffer, 0, read);
            count -= read;
        }
    }

    public static string Prepare(string input, string output)
    {
        var container = ReadContainer(input);
        var root = container.Document;
        if (container.Binary && !HasExternalUri(root)) return input;
        var sourceDir = Path.GetDirectoryName(Path.GetFullPath(input))!;
        var buffers = root["buffers"] as JsonArray ?? new JsonArray();
        var views = root["bufferViews"] as JsonArray;
        if (views == null) root["bufferViews"] = views = new JsonArray();
        var offsets = new long[buffers.Count];
        string bin = output + ".bin";
        try
        {
            using var binary = new FileStream(bin, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            for (int i = 0; i < buffers.Count; i++)
            {
                var b = buffers[i]!.AsObject();
                long size = (long)b["byteLength"]!;
                if (size < 0 || binary.Length + size > uint.MaxValue - MaxJsonBytes)
                    throw new InvalidDataException("The model exceeds the GLB container size limit.");
                Align(binary);
                offsets[i] = binary.Position;
                if (b["uri"] is {} uri)
                {
                    using var source = OpenUri((string)uri!, sourceDir, out _);
                    CopyBytes(source, binary, size);
                }
                else
                {
                    if (i != 0 || size > container.BinaryLength) throw new InvalidDataException("A glTF buffer has no local source.");
                    using var source = File.OpenRead(input);
                    source.Position = container.BinaryOffset;
                    CopyBytes(source, binary, size);
                }
            }
            // EXT_meshopt_compression also uses a buffer and byteOffset within each buffer view.
            foreach (var view in NestedObjects(views).Where(v => v.ContainsKey("buffer")).ToArray())
            {
                int index = (int)view["buffer"]!;
                if (index < 0 || index >= offsets.Length) throw new InvalidDataException("Invalid glTF buffer index.");
                view["byteOffset"] = (view["byteOffset"]?.GetValue<long>() ?? 0) + offsets[index];
                view["buffer"] = 0;
            }
            foreach (var image in root["images"] as JsonArray ?? new JsonArray())
            {
                var img = image!.AsObject();
                if (img["uri"] == null) continue;
                using var source = OpenUri((string)img["uri"]!, sourceDir, out string mime);
                if (source.Length == 0 || source.Length + binary.Length > uint.MaxValue - MaxJsonBytes)
                    throw new InvalidDataException("The texture is empty or exceeds the GLB container size limit.");
                Align(binary);
                views.Add(new JsonObject { ["buffer"]=0, ["byteLength"]=source.Length, ["byteOffset"]=binary.Position });
                source.CopyTo(binary);
                img["bufferView"] = views.Count - 1;
                img["mimeType"] ??= mime;
                img.Remove("uri");
            }
            if (binary.Length > 0) root["buffers"] = new JsonArray(new JsonObject { ["byteLength"]=binary.Length });
            else root.Remove("buffers");
            if (views.Count == 0) root.Remove("bufferViews");
            if (HasExternalUri(root)) throw new InvalidDataException("The glTF model uses an unsupported external extension resource.");
            byte[] json = Encoding.UTF8.GetBytes(root.ToJsonString());
            int padded = checked((json.Length + 3) & ~3);
            if (padded > MaxJsonBytes) throw new InvalidDataException("The packed model JSON exceeds 64 MiB.");
            Align(binary);
            using var writer = new BinaryWriter(new FileStream(output, FileMode.CreateNew, FileAccess.Write));
            writer.Write(Magic); writer.Write(2u); writer.Write(checked((uint)(20L + padded + (binary.Length > 0 ? 8 + binary.Length : 0))));
            writer.Write((uint)padded); writer.Write(JsonChunk); writer.Write(json);
            for (int i=json.Length; i<padded; i++) writer.Write((byte)' ');
            if (binary.Length>0)
            {
                writer.Write(checked((uint)binary.Length)); writer.Write(BinaryChunk);
                binary.Position=0; binary.CopyTo(writer.BaseStream);
            }
            return output;
        }
        finally { if (File.Exists(bin)) File.Delete(bin); }
    }
}
