using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

/// <summary>Copies the source files of one project into its .assets folder and reports those that cannot be found.</summary>
public sealed class AssetBundle
{
    readonly string _projectDirectory, _folder, _directory;
    readonly Action<string, string> _packGltf;
    readonly Dictionary<string, string> _bundled = new(AssetLocator.Paths);
    readonly List<string> _missing = new();

    /// <summary>Full paths of source files that were neither on disk nor in an earlier bundle.</summary>
    public IReadOnlyList<string> Missing => _missing;

    public AssetBundle(string projectFile, Action<string, string> packGltf)
    {
        _projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
        _folder = Path.GetFileNameWithoutExtension(projectFile) + ".assets";
        _directory = Path.Combine(_projectDirectory, _folder);
        _packGltf = packGltf;
        Directory.CreateDirectory(_directory);
    }

    /// <summary>Returns the reference to store in the project: the bundled copy, or the original path of a missing file.</summary>
    public string Add(string source, string preferredName)
    {
        string original = Path.GetFullPath(source), file = AssetLocator.Locate(original);
        if (_bundled.TryGetValue(original, out var known)) return known;
        string reference;
        if (!File.Exists(file))
        {
            _missing.Add(original);
            reference = IsBundled(original) ? Reference(original) : original;
        }
        else if (IsBundled(file)) reference = Reference(file);
        else
        {
            if (preferredName.Length > 180 || preferredName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                preferredName.Contains('/') || preferredName.Contains('\\'))
                preferredName = ProjectDocumentStore.ComputeSha256Hex(preferredName);
            if (Path.GetExtension(file).Equals(".gltf", StringComparison.OrdinalIgnoreCase))
            {
                string packed = Path.Combine(_directory, "pack-" + Guid.NewGuid().ToString("N") + ".glb");
                try
                {
                    _packGltf(file, packed);
                    reference = Reference(Place(packed, Path.ChangeExtension(preferredName, ".glb")));
                }
                finally { TemporaryFiles.Remove(packed); }
            }
            else reference = Reference(Place(file, Path.ChangeExtension(preferredName, Path.GetExtension(file))));
        }
        return _bundled[original] = reference;
    }

    /// <summary>After the project is in its final place, lets the session find these copies when a source disappears.</summary>
    public void Remember(string projectFile)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(projectFile))!;
        foreach (var (source, reference) in _bundled)
            if (!_missing.Contains(source, AssetLocator.Paths))
                AssetLocator.Remember(source, Path.Combine(directory, reference));
    }

    bool IsBundled(string file) => AssetLocator.Paths.Equals(Path.GetDirectoryName(file), Path.GetFullPath(_directory));
    string Reference(string file) => _folder + "/" + Path.GetFileName(file);

    // A bundled file may still be used by another object or by the previous version of the project, so
    // different content gets a name of its own instead of replacing it.
    string Place(string file, string name)
    {
        string target = Path.Combine(_directory, name);
        if (File.Exists(target))
        {
            if (SameContent(file, target)) return target;
            using (var stream = File.OpenRead(file))
                name = Path.GetFileNameWithoutExtension(name) + "-" +
                    Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream))[..16] + Path.GetExtension(name);
            target = Path.Combine(_directory, name);
            if (File.Exists(target) && SameContent(file, target)) return target;
        }
        File.Copy(file, target, true);
        return target;
    }

    static bool SameContent(string first, string second)
    {
        using var a = File.OpenRead(first);
        using var b = File.OpenRead(second);
        if (a.Length != b.Length) return false;
        byte[] left = new byte[1 << 16], right = new byte[1 << 16];
        while (true)
        {
            int count = a.ReadAtLeast(left, left.Length, false);
            if (b.ReadAtLeast(right, right.Length, false) != count || !left.AsSpan(0, count).SequenceEqual(right.AsSpan(0, count))) return false;
            if (count < left.Length) return true;
        }
    }
}
