using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GoPrevis;

public static class SceneArchive
{
    public const string Extension = ".goprevispack";
    const string ProjectEntry = "project.goprevis", SceneEntry = "scene.glb", ManifestEntry = "manifest.json";
    // Archive JSON is decoded into one string; this is the longest string .NET can hold, not a scene-size cap.
    const int MaxText = 0x3FFFFFDF;
    static readonly JsonSerializerOptions Json = new() { WriteIndented=true, PropertyNamingPolicy=JsonNamingPolicy.CamelCase };
    static readonly JsonSerializerOptions ProjectJson = new() { WriteIndented=true };
    static readonly Regex AssetName = new(@"^assets/[a-f0-9]{64}\.[a-z0-9]{1,8}\z", RegexOptions.CultureInvariant);
    static readonly HashSet<string> Media = new(StringComparer.Ordinal)
        { ".png",".jpg",".jpeg",".webp",".bmp",".mp4",".mov",".mkv",".webm",".avi",".m4v",".ogv" };
    const string MissingPrefix="missing/";
    sealed record FileRecord(string Path, string Sha256, long Bytes, string Role);
    sealed record ArchiveManifest(string Format, int Version, string Project, int ProjectSchema, string Scene,
        double SampleTimeSeconds, string CoordinateSystem, List<FileRecord> Files);
    public sealed record Opened(ProjectData Document, string BaseDirectory, string DocumentText);

    public static bool IsArchive(string path) => string.Equals(Path.GetExtension(path), Extension,StringComparison.OrdinalIgnoreCase);
    enum AssetRole { Model, Motion, Reference, Sound }
    static string RoleName(AssetRole role) => role.ToString().ToLowerInvariant();
    static bool Allowed(AssetRole role, string extension) => role switch
    {
        AssetRole.Model => extension == ".glb",
        AssetRole.Motion => extension == ".bvh",
        AssetRole.Reference => Media.Contains(extension),
        AssetRole.Sound => true,
        _ => false
    };
    static void VisitAssets(ProjectData doc, Func<string,AssetRole,string> map, bool writing)
    {
        foreach (var obj in doc.Objects)
        {
            if (!string.IsNullOrWhiteSpace(obj.ModelPath)) obj.ModelPath=map(obj.ModelPath,AssetRole.Model);
            else if (obj.Kind=="imported") throw new InvalidDataException($"The imported model '{obj.Name}' has no source file.");
            foreach (var clip in obj.MotionClips)
            {
                if (obj.Kind=="imported" && !string.IsNullOrEmpty(clip.SourceAnimation))
                {
                    // This is an action embedded in the model's AnimationPlayer.
                    if (!writing && clip.MotionPath!=obj.ModelPath) throw new InvalidDataException("Invalid embedded motion reference.");
                    clip.MotionPath=obj.ModelPath!;
                }
                else if (!string.IsNullOrWhiteSpace(clip.MotionPath)) clip.MotionPath=map(clip.MotionPath,AssetRole.Motion);
                else if (obj.Kind=="actor") throw new InvalidDataException($"Motion '{clip.Name}' has no BVH source.");
            }
            if (obj.MotionClips.Count>0)
            {
                if (!writing && !string.IsNullOrEmpty(obj.MotionPath)) throw new InvalidDataException("Invalid redundant motion reference.");
                obj.MotionPath=null;
            }
            else if (!string.IsNullOrWhiteSpace(obj.MotionPath))
                obj.MotionPath=map(obj.MotionPath,AssetRole.Motion);
            if (obj.Appearance?.PartOverrides != null)
            {
                foreach (var ov in obj.Appearance.PartOverrides)
                    if (!string.IsNullOrWhiteSpace(ov.AlbedoTexturePath))
                        ov.AlbedoTexturePath = map(ov.AlbedoTexturePath, AssetRole.Reference);
            }
        }
        foreach (var camera in doc.Cameras)
            if (!string.IsNullOrWhiteSpace(camera.Reference?.Path)) camera.Reference.Path=map(camera.Reference.Path,AssetRole.Reference);
        foreach (var sound in doc.Sounds) sound.Path=map(sound.Path,AssetRole.Sound);
        foreach (var change in doc.StateChanges)
            if (!string.IsNullOrWhiteSpace(change.ModelPath)) change.ModelPath=map(change.ModelPath,AssetRole.Model);
        if (!string.IsNullOrWhiteSpace(doc.Setup.ReferencePath)) doc.Setup.ReferencePath=map(doc.Setup.ReferencePath,AssetRole.Reference);
    }

    static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);
    static string FileHash(string file) { using var stream=File.OpenRead(file);return Hex(SHA256.HashData(stream)); }
    static string TempDirectory(string parent)
    {
        Directory.CreateDirectory(parent);
        string path=Path.Combine(parent,"stage-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);return path;
    }
    static string WriteEntry(ZipArchive zip,string entryPath,Stream source,long size,CompressionLevel compression)
    {
        using var destination=zip.CreateEntry(entryPath,compression).Open();
        return CopyAndHash(source,destination,size);
    }
    static string CopyAndHash(Stream source,Stream destination,long size)
    {
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] data=new byte[81920]; long count=0;int read;
        while ((read=source.Read(data))>0)
        {
            count+=read;
            if(count>size)throw new InvalidDataException("Archive member size changed or exceeds its declared size.");
            destination.Write(data,0,read);sha.AppendData(data,0,read);
        }
        if(count!=size)throw new InvalidDataException("An archive member is incomplete.");
        return Hex(sha.GetHashAndReset());
    }
    public static string Write(string path, ProjectData snapshot, string baseDirectory, double time,
        Action<string> renderSceneGlb, Func<string,string,string> convertFbx, ICollection<string>? missing=null, IDictionary<string,string>? packed=null)
    {
        path=Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        string stage=TempDirectory(Path.GetTempPath());
        try
        {
            var document=JsonSerializer.Deserialize<ProjectData>(JsonSerializer.SerializeToUtf8Bytes(snapshot))!;
            var records=new List<FileRecord>();
            var entries=new HashSet<string>(StringComparer.Ordinal);
            var paths=new Dictionary<string,string>(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
            string text;
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            using(var zip=new ZipArchive(output,ZipArchiveMode.Create))
            {
                void AddFile(string entryPath,string file,string role,string? expectedHash=null)
                {
                    using var input=File.OpenRead(file);long size=input.Length;
                    if(size==0)throw new InvalidDataException("A required archive asset is empty: "+Path.GetFileName(file));
                    string hash=WriteEntry(zip,entryPath,input,size,CompressionLevel.Fastest);
                    if(expectedHash!=null&&hash!=expectedHash)throw new IOException("An asset changed while the archive was being saved.");
                    records.Add(new(entryPath,hash,size,role));
                }
                string Asset(string source,AssetRole role)
                {
                    string original=Path.GetFullPath(source,baseDirectory),key=RoleName(role)+"|"+original,full=AssetLocator.Locate(original);
                    if(paths.TryGetValue(key,out var previous))return previous;
                    if(!File.Exists(full))
                    {
                        // The scene is worth saving without the file; its name stays so it can be found again.
                        if(missing?.Contains(original)==false)missing.Add(original);
                        string reference=MissingPrefix+Hex(SHA256.HashData(Encoding.UTF8.GetBytes(original)))[..12]+"/"+Path.GetFileName(original);
                        paths.Add(key,reference);return reference;
                    }
                    string ext=Path.GetExtension(full).ToLowerInvariant(),file=full;
                    if(role==AssetRole.Model)
                    {
                        string target=Path.Combine(stage,Guid.NewGuid().ToString("N")+".glb");
                        file=ext switch
                        {
                            ".glb" or ".gltf"=>PortableGltf.Prepare(full,target),
                            ".fbx"=>convertFbx(full,target),
                            _=>throw new InvalidDataException("Unsupported model type: "+ext)
                        };
                        ext=".glb";
                    }
                    // Members are named by content and extension; FFmpeg looks inside the file anyway.
                    if(role==AssetRole.Sound&&!AssetName.IsMatch("assets/"+new string((char)48,64)+ext))ext=".sound";
                    if(!Allowed(role,ext))throw new InvalidDataException($"Unsupported {RoleName(role)} asset: {Path.GetFileName(full)}");
                    string hash=FileHash(file),location="assets/"+hash+ext;
                    if(entries.Add(location))AddFile(location,file,RoleName(role),hash);
                    paths.Add(key,location);if(packed!=null)packed[original]=location;return location;
                }
                VisitAssets(document,Asset,true);
                text=JsonSerializer.Serialize(document,ProjectJson);
                byte[] json=Encoding.UTF8.GetBytes(text);
                using(var stream=new MemoryStream(json,false))records.Add(new(ProjectEntry,WriteEntry(zip,ProjectEntry,stream,json.Length,CompressionLevel.Optimal),json.Length,"document"));
                string preview=Path.Combine(stage,SceneEntry);
                renderSceneGlb(preview);PortableGltf.ValidatePortable(preview);AddFile(SceneEntry,preview,"static-interchange");
                var manifest=new ArchiveManifest("GoPrevis Scene Archive",1,ProjectEntry,document.Version,SceneEntry,time,"glTF 2.0, Y up, metres",records);
                using var writer=zip.CreateEntry(ManifestEntry,CompressionLevel.Optimal).Open();JsonSerializer.Serialize(writer,manifest,Json);
            }
            File.Move(temp,path,true);
            return text;
        }
        finally
        {
            TemporaryFiles.Remove(temp);TemporaryFiles.Remove(stage);
        }
    }

    /// <summary>Unpacks one asset into the cache that opening the archive uses; null when the archive no longer holds it.</summary>
    public static string? Unpack(string path,string member,string cacheDirectory)
    {
        string target=Path.Combine(Path.GetFullPath(cacheDirectory),member);
        if(File.Exists(target)&&FileHash(target)==Path.GetFileNameWithoutExtension(member))return target;
        if(!File.Exists(path))return null;
        using var zip=ZipFile.OpenRead(path);
        if(zip.GetEntry(member) is not {} entry)return null;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{entry.ExtractToFile(temp);File.Move(temp,target,true);}finally{TemporaryFiles.Remove(temp);}
        return target;
    }

    public static Opened Open(string path,string cacheDirectory)
    {
        cacheDirectory=Path.GetFullPath(cacheDirectory);
        string stage=TempDirectory(cacheDirectory);
        try
        {
            using var zip=ZipFile.OpenRead(path);
            var dict=new Dictionary<string,ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in zip.Entries)
            {
                string name=entry.FullName;
                if(name!=ManifestEntry&&name!=ProjectEntry&&name!=SceneEntry&&!AssetName.IsMatch(name))
                    throw new InvalidDataException("Unexpected archive path: "+name);
                if(!dict.TryAdd(name,entry)||entry.Length<1)
                    throw new InvalidDataException("Duplicate or empty archive member: "+name);
            }
            if(!dict.TryGetValue(ManifestEntry,out var manifestEntry))
                throw new InvalidDataException("The archive manifest is missing.");
            string ReadText(ZipArchiveEntry entry)
            {
                if(entry.Length>MaxText)throw new InvalidDataException("Archive JSON "+entry.FullName+" is longer than the largest text .NET can hold in memory.");
                using var input=entry.Open();using var output=new MemoryStream((int)entry.Length);CopyAndHash(input,output,entry.Length);
                return new UTF8Encoding(false,true).GetString(output.GetBuffer(),0,(int)output.Length);
            }
            var manifest=JsonSerializer.Deserialize<ArchiveManifest>(ReadText(manifestEntry),Json);
            if(manifest==null||manifest.Format!="GoPrevis Scene Archive"||manifest.Version!=1||manifest.Project!=ProjectEntry||
                manifest.Scene!=SceneEntry||manifest.Files==null||manifest.Files.Count+1!=dict.Count||
                !dict.ContainsKey(ProjectEntry)||!dict.ContainsKey(SceneEntry))
                throw new InvalidDataException("Unsupported or incomplete GoPrevis scene archive.");
            var declared=new HashSet<string>(StringComparer.Ordinal);string? projectText=null;
            var stagedAssets=new List<(string File,string Member)>();
            foreach(var file in manifest.Files)
            {
                if(file==null||file.Path==null||file.Path==ManifestEntry||!declared.Add(file.Path)||!dict.TryGetValue(file.Path,out var entry)||
                    file.Path!=entry.FullName||entry.Length!=file.Bytes||file.Sha256?.Length!=64)
                    throw new InvalidDataException("Invalid file inventory in the scene archive.");
                if(file.Path==ProjectEntry)
                {
                    projectText=ReadText(entry);
                    if(Hex(SHA256.HashData(Encoding.UTF8.GetBytes(projectText)))!=file.Sha256)throw new InvalidDataException("The archived document is damaged.");
                    continue;
                }
                string local=Path.Combine(stage,Path.GetFileName(entry.FullName));
                using(var input=entry.Open())
                using(var output=new FileStream(local,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    if(CopyAndHash(input,output,file.Bytes)!=file.Sha256)throw new InvalidDataException("Archive checksum mismatch: "+file.Path);
                if(file.Path==SceneEntry){PortableGltf.ValidatePortable(local);continue;}
                if(Path.GetFileNameWithoutExtension(file.Path)!=file.Sha256)throw new InvalidDataException("Asset hash does not match its name.");
                if(Path.GetExtension(local)==".glb")PortableGltf.ValidatePortable(local);
                stagedAssets.Add((local,file.Path));
            }
            var document=JsonSerializer.Deserialize<ProjectData>(projectText??"null")??throw new InvalidDataException("Empty project in archive.");
            if(document.Version!=manifest.ProjectSchema||document.Version<1||document.Version>ProjectData.CurrentVersion)
                throw new InvalidDataException("The archive uses an unsupported project version.");
            VisitAssets(document,(member,role)=>
            {
                if(member.StartsWith(MissingPrefix,StringComparison.Ordinal))return member;
                if(!AssetName.IsMatch(member)||!declared.Contains(member)||!Allowed(role,Path.GetExtension(member)))
                    throw new InvalidDataException("The archived project has an invalid "+RoleName(role)+" reference.");
                return member;
            },false);
            Directory.CreateDirectory(Path.Combine(cacheDirectory,"assets"));
            foreach(var (local,member) in stagedAssets)
            {
                string final=Path.Combine(cacheDirectory,member);
                if(File.Exists(final)&&FileHash(final)==Path.GetFileNameWithoutExtension(member))continue;
                File.Move(local,final,true);
            }
            return new(document,cacheDirectory,projectText!);
        }
        finally { TemporaryFiles.Remove(stage); }
    }
}
