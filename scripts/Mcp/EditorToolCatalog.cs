using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis.Mcp;

internal static class EditorToolCatalog
{
    static JsonObject Type(string name) => new() { ["type"] = name };
    static JsonObject Text() => Type("string");
    static JsonObject Number() => Type("number");
    static JsonObject Fields(string required, params (string Name, JsonNode Schema)[] fields)
    {
        var properties = new JsonObject();
        foreach (var field in fields) properties[field.Name] = field.Schema;
        return new JsonObject {
            ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false,
            ["required"] = new JsonArray(required.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => (JsonNode?)JsonValue.Create(v)).ToArray())
        };
    }
    static JsonObject Items(JsonNode item, int max) => new() { ["type"]="array", ["items"]=item, ["maxItems"]=max };
    static JsonObject Vector(int size) => new() { ["type"]="array", ["items"]=Number(), ["minItems"]=size, ["maxItems"]=size };
    static JsonObject XYZ() => Vector(3);
    static JsonObject Edit(string op, string required, params (string,JsonNode)[] fields) =>
        Fields("op id " + required, new (string,JsonNode)[]{("op",new JsonObject {["const"]=op}),("id",Text())}.Concat(fields).ToArray());
    static JsonObject Points() => Items(Fields("time position", ("time",Number()), ("position",XYZ()), ("easing",Text())),128);
    static JsonObject Profile() => Fields("outline depth",
        ("outline",new JsonObject {["type"]="array",["minItems"]=3,["maxItems"]=128,["items"]=Vector(2)}),
        ("depth",Number()),("materialObjectId",Text()),("materialPart",Text()),("materialSurface",Type("integer")));
    static JsonObject Geometry() => Fields("vertices triangles",
        ("vertices",Items(XYZ(),4096)),("triangles",Items(Type("integer"),24576)),("uvs",Items(Vector(2),4096)),
        ("materialObjectId",Text()),("materialPart",Text()),("materialSurface",Type("integer")));
    static JsonObject Operations()
    {
        var forms = new JsonArray(
            Edit("add_object","assetId",("assetId",Text()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ())),
            Edit("import_glb","file",("file",Text()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ())),
            Edit("copy_geometry","sourceObjectId",("sourceObjectId",Text()),("sourcePart",Text()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ())),
            Edit("extrude_profile","profile",("profile",Profile()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ())),
            Edit("create_mesh","geometry",("geometry",Geometry()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ())),
            Edit("remove_item",""),
            Edit("set_shot","",("duration",Number()),("fps",Type("integer")),("width",Type("integer")),("height",Type("integer"))),
            Edit("add_camera","",("name",Text()),("position",XYZ()),("rotation",XYZ()),("focalLength",Number())),
            Edit("set_path","points",("points",Points()),("orientToPath",Type("boolean")),("timing",Text())),
            Edit("add_motion","motionId start duration",("motionId",Text()),("start",Number()),("duration",Number()),("speed",Number()),("sourceIn",Number()),("blendIn",Number()),("loop",Type("boolean")),("inPlace",Type("boolean"))),
            Edit("camera_follow","targetId",("targetId",Text()),("offset",XYZ()),("lookAtOffset",XYZ()),("smoothness",Number())),
            Edit("set_property","path value",("path",Text()),("value",Number())),
            Edit("key_property","path value time",("path",Text()),("value",Number()),("time",Number()),("easing",Text())),
            Edit("camera_orbit","targetId radius duration",("targetId",Text()),("radius",Number()),("duration",Number()),("start",Number()),("degrees",Number()),("height",Number())),
            Edit("camera_path","points",("points",Points()),("targetId",Text()),("aimPoints",Points()),("timing",Text())));
        return Items(new JsonObject {["oneOf"]=forms},128);
    }
    static readonly Dictionary<string,JsonObject> EditSchemas = Operations()["items"]!["oneOf"]!.AsArray()
        .Select(x => x!.AsObject()).ToDictionary(x => x["properties"]!["op"]!["const"]!.GetValue<string>());

    internal static void ValidateEdit(JsonObject operation,string kind)
    {
        if(!EditSchemas.TryGetValue(kind,out var schema))throw new ArgumentException("Unknown edit operation: "+kind);
        void ValidateFields(JsonObject value, JsonObject shape)
        {
            var allowed=shape["properties"]!.AsObject();
            foreach(var field in value)
                if(!allowed.ContainsKey(field.Key))throw new ArgumentException("Unknown "+kind+" field: "+field.Key);
            foreach(var required in shape["required"]!.AsArray())
            {
                string key=required!.GetValue<string>();
                if(value[key]==null)throw new ArgumentException(kind+" requires "+key+".");
            }
            foreach(var field in value)
                if(field.Value is JsonObject nested && allowed[field.Key] is JsonObject child && child["properties"]!=null)
                    ValidateFields(nested,child);
                else if(field.Value is JsonArray array && allowed[field.Key]?["items"] is JsonObject item && item["properties"]!=null)
                    foreach(var element in array)
                        ValidateFields(element as JsonObject ?? throw new ArgumentException("Expected a path point."),item);
        }
        ValidateFields(operation,schema);
    }
    internal static JsonObject List()
    {
        var tools = new JsonArray();
        void Add(string name,string description,JsonObject schema,bool readOnly)
        {
            tools.Add(new JsonObject { ["name"]=name, ["description"]=description, ["inputSchema"]=schema,
                ["annotations"]=new JsonObject {["readOnlyHint"]=readOnly,["openWorldHint"]=false} });
        }
        Add("get_scene","Inspect the live document, including unsaved edits, selectedId, camera, playhead and evaluated world bounds in metres. Y up, camera forward -Z. Page objects with offset/limit. Use revision for edits.",Fields("",("query",Text()),("offset",Type("integer")),("limit",Type("integer"))),true);
        Add("open_project","Open a local .goprevis project or .goprevispack archive by absolute path. Call get_scene first and pass its revision. If the current scene has unsaved edits, save it before switching.",Fields("path expectedRevision",("path",Text()),("expectedRevision",Text())),false);
        Add("save_project","Save the current named project or archive with its live edits. For an untitled scene use save_project_as. Pass the revision from get_scene or apply_edits.",Fields("expectedRevision",("expectedRevision",Text())),false);
        Add("save_project_as","Save the current scene as a new .goprevis project or .goprevispack archive at an absolute local path. The newly saved copy becomes the active project. Choose an unused filename.",Fields("path expectedRevision",("path",Text()),("expectedRevision",Text())),false);
        Add("get_properties","Inspect a target's editable channel paths, units, limits, evaluated values and key counts. Use an object/camera ID, 'scene', or 'selected'.",Fields("id",("id",Text()),("query",Text()),("offset",Type("integer")),("limit",Type("integer"))),true);
        Add("inspect_object","Inspect a scene object's mesh parts, evaluated world bounds and surface materials. Page or filter the result and use the returned part path to frame or reuse a detail.",Fields("id",("id",Text()),("query",Text()),("offset",Type("integer")),("limit",Type("integer"))),true);
        Add("inspect_view","Scout the scene from a temporary camera. Modes: top, front, side, reverse_camera or perspective. For perspective supply world position and target (XYZ metres). Use focusId and optional focusPart for a detail, orthoSize for orthographic framing in metres, cutHeight in world Y for a top section below a roof, or cameraId for the reverse view. Returns a PNG and its caption; restores the shot and playhead.",Fields("mode",("mode",new JsonObject {["type"]="string",["enum"]=new JsonArray("top","front","side","reverse_camera","perspective")}),("focusId",Text()),("focusPart",Text()),("cameraId",Text()),("position",XYZ()),("target",XYZ()),("time",Number()),("width",Type("integer")),("orthoSize",Number()),("cutHeight",Number())),true);
        Add("search_library","Find exact model, motion or pose IDs and compatible actor families in this editor.",Fields("kind query",("kind",Text()),("query",Text()),("family",Text())),true);
        Add("apply_edits","Apply a batch to the live document in one Undo. Use structural operations first, then property operations. New IDs must be unique. Time is seconds, angles are degrees. Use paths for travel and camera_orbit for an orbit. Camera path/orbit replaces the camera travel controller. import_glb accepts a self-contained GLB inside the current project folder. set_property follows editor auto-key rules. key_property uses an exact path from get_properties. Edits stay unsaved.",Fields("expectedRevision operations",("expectedRevision",Text()),("operations",Operations())),false);
        Add("preview_frame","Render the specified camera and time as a PNG image. Defaults to active camera at current time. Width 160–1280 px. The editor returns to its original time.",Fields("",("cameraId",Text()),("time",Number()),("width",Type("integer"))),true);
        Add("select_item","Select an object or camera in the editor. Selecting a camera also makes it active.",Fields("id",("id",Text())),false);
        Add("set_playhead","Stop playback and move the editor playhead to time in seconds.",Fields("time",("time",Number())),false);
        Add("undo_edit","Undo the latest MCP batch if it is still the most recent edit. Pass its returned revision.",Fields("expectedRevision",("expectedRevision",Text())),false);
        Add("export_animated_scene","Export the full evaluated shot from the live project. Choose an unused absolute local filename ending in .glb, .gltf or .blend. The .blend format requires Blender on the editor machine. Returns a jobId; poll get_scene_export_status until completed or failed.",Fields("expectedRevision path",("expectedRevision",Text()),("path",Text())),false);
        Add("get_scene_export_status","Read progress and the result of the last animated 3D export in this editor.",Fields("jobId",("jobId",Text())),true);
        Add("cancel_scene_export","Cancel an active animated scene export. Query its status to confirm cancellation.",Fields("jobId",("jobId",Text())),false);
        return new JsonObject {["tools"]=tools};
    }
}
