using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace GoPrevis.Mcp;

internal static class EditorToolCatalog
{
    static JsonObject Type(string name) => new() { ["type"] = name };
    static JsonObject Text(string? description = null)
    {
        var obj = Type("string");
        if (!string.IsNullOrEmpty(description)) obj["description"] = description;
        return obj;
    }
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
    static JsonObject Listed(string about,JsonNode item) { var list=Items(item); list["description"]=about; return list; }
    static JsonObject Items(JsonNode item) => new() { ["type"]="array", ["items"]=item };
    static JsonObject Vector(int size) => new() { ["type"]="array", ["items"]=Number(), ["minItems"]=size, ["maxItems"]=size };
    static JsonObject ShiftText(string side) { var value=Number(); value["description"]="Lens shift as a part of the picture width, the same number as in Blender. Positive shows more "+side+"; the camera position and direction stay."; return value; }
    static JsonObject XYZ() => Vector(3);
    static JsonObject SceneTime(string more="") { var value=Number(); value["description"]=("Seconds of the scene, not of the film. "+more).Trim(); return value; }
    static JsonObject Place() { var value=Type("integer"); value["description"]="Position in the film: 1 plays first."; return value; }
    static JsonObject Edit(string op, string required, params (string,JsonNode)[] fields) =>
        Fields("op id " + required, new (string,JsonNode)[]{("op",new JsonObject {["const"]=op}),("id",Text())}.Concat(fields).ToArray());
    static JsonObject Points() => Items(Fields("time position", ("time",Number()), ("position",XYZ()), ("easing",Text())));
    static JsonObject Profile() => Fields("outline depth",
        ("outline",new JsonObject {["type"]="array",["minItems"]=3,["items"]=Vector(2)}),
        ("depth",Number()),("materialObjectId",Text()),("materialPart",Text()),("materialSurface",Type("integer")));
    static JsonObject Geometry() => Fields("vertices triangles",
        ("vertices",Items(XYZ())),("triangles",Items(Type("integer"))),("uvs",Items(Vector(2))),
        ("smoothAngle",new JsonObject {["type"]="number",["description"]="Faces meeting at a smaller angle in degrees look like one curved surface, e.g. 40 for a column. Without it every face is flat."}),
        ("sharpEdges",Items(new JsonObject {["type"]="array",["minItems"]=2,["maxItems"]=2,["items"]=Type("integer"),["description"]="Two vertex indices of an edge that stays sharp."})),
        ("normals",Items(XYZ())),
        ("materialObjectId",Text()),("materialPart",Text()),("materialSurface",Type("integer")));
    static JsonObject Built() => Fields("name key",("name",Text("The set a script writes, e.g. Pavilion.")),("key",Text("The part of the set. Empty for the group that holds the set.")),("mesh",Text("What the script calls the shape of this part.")));
    static JsonObject Parent() => Text("Object or group this one belongs to. Its position, rotation and scale are then inside the parent. Empty: the world.");
    static JsonObject Numbers(string description) => new() { ["type"]="object",["description"]=description,["additionalProperties"]=Number() };
    static JsonObject Operations()
    {
        var forms = new JsonArray(
            Edit("add_object","assetId",("assetId",Text()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("parent",Parent()),("build",Built())),
            Edit("import_glb","file",("file",Text("Project-relative path to a self-contained .glb file inside the current saved project folder, e.g. '09c_Oberon.glb' or 'props/panel.glb'. Unlike open_project and save_project_as (which take absolute paths), import_glb requires a relative path.")),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("parent",Parent()),("build",Built())),
            Edit("copy_geometry","sourceObjectId",("sourceObjectId",Text()),("sourcePart",Text()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("parent",Parent()),("build",Built())),
            Edit("extrude_profile","profile",("profile",Profile()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ()),("parent",Parent()),("build",Built())),
            Edit("create_mesh","geometry",("geometry",Geometry()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ()),("parent",Parent()),("build",Built())),
            Edit("create_image_plane","image width height",("image",Text("Project-relative path to a local image (.png, .jpg, .jpeg, .webp, .bmp) inside the saved project folder, e.g. 'oberon_clean.png'. Packed directly inside the generated GLB.")),("width",Number()),("height",Number()),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("unshaded",Type("boolean")),("doubleSided",Type("boolean")),("alphaMode",Text("opaque, alpha, or scissor")),("uvRect",Vector(4)),("roughness",Number()),("metallic",Number()),("parent",Parent()),("build",Built())),
            Edit("set_part_visibility","part visible",("part",Text("Part path returned by inspect_object.")),("visible",Type("boolean"))),
            Edit("override_part_material","part",("part",Text("Part path returned by inspect_object.")),("surfaceIndex",Type("integer")),("image",Text("Project-relative path to an image inside the saved project folder, bundled into .assets on Save/Save As.")),("color",Items(Number())),("unshaded",Type("boolean")),("doubleSided",Type("boolean")),("alphaMode",Text("opaque, alpha, or scissor")),("roughness",Number()),("metallic",Number()),("uvScale",Vector(2)),("uvOffset",Vector(2)),("clear",Type("boolean"))),
            Edit("replace_model","",("geometry",Geometry()),("alsoIds",Items(Text("More objects that get the same new model."))),("build",Built()),("file",Text("Project-relative .glb. Without it the file the model was imported from is read again.")),("scope",Text("all (every object and state with this model, the default) or this (only this object)")),("stateChangeId",Text("Replace the other model of this state change instead of the object's own one.")),("partMap",new JsonObject{["type"]="object",["description"]="Old part to new part, for parts with settings that were not recognised."}),("drop",Items(Text("Part whose settings are given up on purpose.")))),
            Edit("set_state","",("name",Text()),("notes",Text()),("copyFrom",Text("State whose changes a new one starts with."))),
            Edit("remove_state",""),
            Edit("set_working_state",""),
            Edit("set_state_change","",("stateId",Text("Without it the change applies in every state.")),("cameraId",Text("Only for this camera. Without it for all.")),("part",Text("Part of the model from inspect_object. A part takes visible only.")),("visible",Type("boolean")),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("values",new JsonObject{["type"]="object",["description"]="Property path to number; null removes it from the change."}),("file",Text("Project-relative .glb shown instead of the object's own model; empty removes it.")),("enabled",Type("boolean"))),
            Edit("remove_state_change",""),
            Edit("set_check","",("name",Text()),("cameraId",Text()),("stateId",Text("State to check, or scene for the shared scene.")),("start",Number()),("end",Number()),("expect",Text("visible (in the picture and not covered, the default), in_frame (may be covered) or hidden (must not be seen)")),("points",Items(Fields("",("name",Text()),("objectId",Text()),("part",Text()),("bone",Text()),("position",XYZ())))),("allowBlockers",Items(Text("Object that may cover the points on purpose.")))),
            Edit("remove_check",""),
            Edit("create_group","",("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("parent",Parent()),("build",Built())),
            Edit("create_shape","type",("type",new JsonObject{["type"]="string",["enum"]=new JsonArray("dome"),["description"]="A shape whose numbers can be edited later, by hand in Properties or with set_item."}),("shape",Numbers("dome: radius, height, ribs, ribDepth (part of the radius), thickness (0 is solid), sides, rings, smooth (degrees).")),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ()),("parent",Parent()),("build",Built())),
            Edit("copy_object","sourceId",("sourceId",Text("Object to copy with its look, keys and path. A group is copied with everything in it.")),("linked",new JsonObject{["type"]="boolean",["description"]="true (default): the copy shares its model, so replace_model with scope all changes both. false: the copy keeps its own."}),("name",Text()),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ()),("parent",Parent()),("build",Built())),
            Edit("follow_point","sourceId",("sourceId",Text("Object with the point, for example a dome from create_shape.")),("point",Text("Name of the point: top of a dome (the default). get_scene with includeBase lists them under base.shape.points.")),("axis",Text("X, Y (the default) or Z of the position that follows.")),("offset",new JsonObject{["type"]="number",["description"]="Metres added to the point. Without it the object stays where it is at the playhead, or keeps the offset when it follows this point already."}),("overwrite",new JsonObject{["type"]="boolean",["description"]="true also replaces keys, state values or another followed point on this axis."}),("build",Built())),
            Edit("unfollow_point","",("axis",Text("X, Y or Z. Without it all. The object stays where it is at the playhead.")),("build",Built())),
            Edit("remove_item","",("build",Built())),
            Edit("set_folder","",("name",Text("Creates the folder of the scene tree or changes it. A folder keeps things in order; what is in it does not move with it. Use create_group for that.")),("parentId",Text("Folder this one is in. Empty: right in its section.")),("section",new JsonObject{["type"]="string",["enum"]=new JsonArray("cameras","characters","set","lights"),["description"]="Part of the tree that lists the folder. set (Set & props) is the default."}),("hidden",new JsonObject{["type"]="boolean",["description"]="true hides everything in the folder and keeps the settings of the single objects."}),("locked",Type("boolean")),("itemIds",Items(Text("Objects and cameras to put into the folder.")))),
            Edit("remove_folder",""),
            Edit("set_item","",("name",Text()),("folderId",Text("Folder of the scene tree from get_scene. Empty: no folder.")),("position",XYZ()),("rotation",XYZ()),("scale",XYZ()),("color",XYZ()),("focalLength",Number()),("parent",Parent()),("shape",Numbers("Values of a create_shape object to change, e.g. {\"height\": 2}.")),("type",Text("With shape: turns an ordinary model into this shape, e.g. dome.")),("ownModel",new JsonObject{["type"]="boolean",["description"]="true: replace_model with scope all leaves this object alone."}),("build",Built())),
            Edit("set_shot","",("duration",Number()),("fps",Number()),("width",Type("integer")),("height",Type("integer"))),
            Edit("set_shots","shots",("shots",Listed("The complete cut in the order it plays; it replaces the list. For one change use add_shot, edit_shot, split_shot or remove_shot.",Fields("cameraId start end",("id",Text("Keep the id of an existing shot. Omit it for a new one.")),("name",Text()),("cameraId",Text()),("start",Number()),("end",Number()),("stateId",Text("State of the scene in this shot. Without it an existing shot keeps its state.")),("notes",Text("Storyboard notes: action, dialogue.")))))),
            Edit("add_shot","cameraId",("cameraId",Text()),("name",Text("Without it the next free name: SH010, SH020 and so on.")),("start",SceneTime("Without it where the last shot ends.")),("end",SceneTime("Without it the end of the scene.")),("place",Place()),("stateId",Text("State of the scene in this shot, or scene for the shared one.")),("notes",Text("Storyboard notes: action, dialogue."))),
            Edit("edit_shot","",("name",Text()),("cameraId",Text()),("start",SceneTime()),("end",SceneTime()),("place",Place()),("stateId",Text("State of the scene in this shot, or scene for the shared one.")),("notes",Text())),
            Edit("split_shot","time",("time",SceneTime("The new shot starts here.")),("newId",Text("ID of the new shot, the part after the cut.")),("cameraId",Text("Camera of the new shot. Without it the same one.")),("name",Text("Name of the new shot.")),("stateId",Text()),("notes",Text())),
            Edit("remove_shot",""),
            Edit("set_sounds","sounds",("sounds",Items(Fields("start",("id",Text("Keep the id of an existing sound. Omit it for a new one.")),("name",Text()),("path",Text("Absolute path of a sound or video file. An existing sound keeps its file without it.")),("start",Number()),("offset",Number()),("duration",Number()),("volumeDb",Number()),("muted",Type("boolean")))))),
            Edit("add_camera","",("name",Text()),("position",XYZ()),("rotation",XYZ()),("focalLength",Number()),("build",Built())),
            Edit("set_path","points",("points",Points()),("orientToPath",Type("boolean")),("timing",Text())),
            Edit("add_motion","motionId start duration",("motionId",Text()),("start",Number()),("duration",Number()),("speed",Number()),("sourceIn",Number()),("blendIn",Number()),("loop",Type("boolean")),("inPlace",Type("boolean"))),
            Edit("set_camera_optics","",("sensorWidth",Number()),("shiftX",ShiftText("right")),("shiftY",ShiftText("above")),("depthOfField",Type("boolean")),("aperture",Number()),("focusDistance",Number()),("focusTargetId",Text("Object the focus stays on. Empty: focusDistance is used."))),
            Edit("camera_follow","targetId",("targetId",Text()),("offset",XYZ()),("lookAtOffset",XYZ()),("smoothness",Number())),
            Edit("set_property","path value",("path",Text()),("value",Number()),("build",Built())),
            Edit("key_property","path value time",("path",Text()),("value",Number()),("time",Number()),("easing",Text())),
            Edit("import_motion","file",("file",Text("Motion file (.json): absolute path, or relative to the saved project. Its format is in the recipes resource goprevis://help/agent/recipes.")),("track",Text("Track of the file. Without it the track with this item's ID or name, or the only one.")),("start",Number()),("end",Number()),("channels",Items(Text("position, rotation or scale"))),("timeOffset",Number()),("tolerance",Number()),("toleranceDegrees",Number())),
            Edit("reach","time",("hand",Text("RightHand or LeftHand. Without it the closer one.")),("time",Number()),("targetId",Text("Object to touch or grasp. Without position the hand goes to its side or its surface; what the hand already holds is put on top of it.")),("position",XYZ()),("bone",Text("Bone of a targetId character. Head is its mouth.")),("part",Text("Part of the target model from inspect_object.")),("from",Number()),("until",Number()),("back",Number()),("lean",new JsonObject{["type"]="boolean",["description"]="true (default): the torso leans when the arm alone is too short."}),("easing",Text("Linear, Ease in/out (default), Curved, Stop or Hold"))),
            Edit("attach_object","time targetId",("time",Number()),("targetId",Text("Object that takes hold of this one from the time on.")),("bone",Text("Bone of a character, from sample_scene with includeBones.")),("part",Text("Moving part of the target model: a path returned by inspect_object.")),("until",Number()),("position",XYZ()),("rotation",XYZ()),("inheritRotation",Type("boolean")),("keepMotion",Type("boolean"))),
            Edit("release_object","time",("time",Number())),
            Edit("move_hand_over","time to",("time",Number()),("to",Number())),
            Edit("remove_hand_over","time",("time",Number())),
            Edit("camera_orbit","targetId radius duration",("targetId",Text()),("radius",Number()),("duration",Number()),("start",Number()),("degrees",Number()),("height",Number())),
            Edit("camera_path","points",("points",Points()),("targetId",Text()),("aimPoints",Points()),("timing",Text())));
        return Items(new JsonObject {["oneOf"]=forms});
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
        Add("get_scene","Inspect the live document, including unsaved edits, selectedId, camera, playhead, shots of the cut, sounds, folders, the open workspace and evaluated world bounds in metres. Y up, camera forward -Z. Returns 50 objects unless limit asks for more; offset skips some. Use revision for edits.",Fields("",("query",Text()),("offset",Type("integer")),("limit",Type("integer")),("includeBase",new JsonObject {["type"]="boolean",["description"]="Add each object's stored values without keys and states: local position, rotation, scale, color and the content key of its model. Cameras: position, rotation and focalLength."})),true);
        Add("open_project","Open a local .goprevis project or .goprevispack archive by absolute path. Call get_scene first and pass its revision. If the current scene has unsaved edits, save it before switching.",Fields("path expectedRevision",("path",Text()),("expectedRevision",Text())),false);
        Add("save_project","Save the current named project or archive with its live edits. For an untitled scene use save_project_as. Pass the revision from get_scene or apply_edits.",Fields("expectedRevision",("expectedRevision",Text())),false);
        Add("save_project_as","Save the current scene as a new .goprevis project or .goprevispack archive at an absolute local path. The newly saved copy becomes the active project. Choose an unused filename.",Fields("path expectedRevision",("path",Text()),("expectedRevision",Text())),false);
        Add("get_properties","Inspect a target's editable channel paths, units, limits, evaluated values and key counts. Use an object/camera ID, 'scene', or 'selected'.",Fields("id",("id",Text()),("query",Text()),("offset",Type("integer")),("limit",Type("integer"))),true);
        Add("get_states","List the states of the scene, their changes, camera exceptions and continuity checks with the last results. A change wins over keys and shared settings; a camera exception wins over a state. compare takes two views ({stateId, cameraId}) and returns every value that differs.",Fields("",("targetId",Text("Only changes of this object, or of \"scene\".")),("compare",Items(Fields("",("stateId",Text()),("cameraId",Text()))))),true);
        Add("check_continuity","Run continuity checks (set_check) frame by frame and report for every point the first bad frame, the object and part that covers it, the position in the picture and the depth. The outcome is stored with the check.",Fields("",("ids",Items(Text()))),false);
        Add("check_scene","Check a set before handing it over. Changes nothing. ground: upper sides lying in the plane of the visible ground, which flicker (feet standing on it are fine). meshes: triangles without area, neighbouring faces turned against each other, closed surfaces inside out. intersections: objects that overlap by more than the tolerance; less is a contact. support: parts that no contact connects with the ground. clearance: the narrowest place, headroom and obstacles along a route. Every problem gives a sentence, IDs, names, a place and its distance. Without checks: ground, meshes and support, intersections with ids, clearance with route; parts of a set often overlap on purpose. A group ID stands for everything in it.",Fields("",("checks",Items(new JsonObject{["type"]="string",["enum"]=new JsonArray("ground","meshes","intersections","support","clearance")})),("ids",Items(Text("Only these objects or groups."))),("against",Items(Text("With ids: compare only with these, and give the distance of pairs that do not meet."))),("ignore",Items(Text("Objects or groups to leave out, e.g. the actor who walks the route."))),("allowed",Items(new JsonObject{["type"]="array",["items"]=Text(),["description"]="Two IDs that overlap on purpose."})),("tolerance",new JsonObject{["type"]="number",["description"]="Metres that count as a contact, 0.01 by default."}),("route",Items(new JsonObject{["type"]="array",["items"]=Number(),["description"]="Point on the floor, [x, y, z]."})),("height",new JsonObject{["type"]="number",["description"]="Height that has to be free above the route, 2 m by default."}),("step",new JsonObject{["type"]="number",["description"]="Lower things are stepped over, 0.2 m by default."}),("minWidth",new JsonObject{["type"]="number",["description"]="Report a narrower route as a problem."}),("limit",Type("integer"))),true);
        Add("find_outdated_renders","Compare the pictures of a render_batch with the scene as it is now and list the ones a later change made out of date, with the objects that changed. Depth, masks and pose from GoPrevis 0.33.0 to 0.34.6 are listed too when a point light casts shadows, because they can be black. Shadows of objects outside the picture are not compared.",Fields("",("manifest",Text("Absolute path of batch-manifest.json or its folder. Without it the last batch."))),true);
        Add("inspect_object","Inspect a scene object's mesh parts, evaluated world bounds and surface materials. Page or filter the result and use the returned part path to frame or reuse a detail.",Fields("id",("id",Text()),("query",Text()),("offset",Type("integer")),("limit",Type("integer"))),true);
        Add("inspect_view","Scout the scene from a temporary camera. Modes: top, front, side, reverse_camera or perspective. For perspective supply world position and target (XYZ metres). Use focusId and optional focusPart for a detail, orthoSize for orthographic framing in metres, cutHeight in world Y for a top section below a roof, or cameraId for the reverse view. Returns a PNG and its caption; restores the shot and playhead.",Fields("mode",("mode",new JsonObject {["type"]="string",["enum"]=new JsonArray("top","front","side","reverse_camera","perspective")}),("focusId",Text()),("focusPart",Text()),("cameraId",Text()),("position",XYZ()),("target",XYZ()),("time",Number()),("width",Type("integer")),("orthoSize",Number()),("cutHeight",Number()),("stateId",Text()),("hide",Items(Text()))),true);
        Add("search_library","Find exact model, motion or pose IDs and compatible actor families in this editor.",Fields("kind query",("kind",Text()),("query",Text()),("family",Text())),true);
        Add("apply_edits","Apply a batch to the live document in one Undo. Use structural operations first, then property operations. New IDs must be unique. Time is seconds, angles are degrees. Use paths for travel and camera_orbit for an orbit. Camera path/orbit replaces the camera travel controller. import_glb, create_image_plane and override_part_material require a project-relative file inside the current saved project folder (e.g. '09c_Oberon.glb' or 'oberon_clean.png'); open_project and save_project_as take absolute paths. set_part_visibility and override_part_material adjust individual parts on a specific instance without repacking the GLB. set_property follows editor auto-key rules. key_property uses an exact path from get_properties. Edits stay unsaved.",Fields("expectedRevision operations",("expectedRevision",Text()),("operations",Operations()),("dryRun",new JsonObject{["type"]="boolean",["description"]="Try the batch and return its results without changing the scene."})),false);
        Add("preview_frame","Render the specified camera and time as a PNG image. Defaults to active camera at current time. shotId shows a shot of the cut through its camera and in its state, filmTime what the film shows at that moment. Width 160–1280 px. The editor returns to its original time.",Fields("",("cameraId",Text()),("time",SceneTime("With shotId the middle of the shot without it.")),("shotId",Text("Shot from get_scene.")),("filmTime",new JsonObject{["type"]="number",["description"]="Seconds from the beginning of the film."}),("width",Type("integer")),("stateId",Text("State to show, or scene for the shared scene. Without it the working state.")),("hide",Items(Text("Object ID to leave out, or actors for all people and animals.")))),true);
        Add("preview_cut","See the whole film at a glance: a picture of every shot through its camera and in its state, on sheets of up to 24, with a caption that lists the name, camera, scene time and film time of each picture. Use it after every change of the cut. The editor returns to its original time.",Fields("",("shotIds",Items(Text("Only these shots. Without it all."))),("framesPerShot",new JsonObject{["type"]="integer",["description"]="1 (default) is the middle of each shot, 2 its first and last frame, 3 and more also between them."}),("width",new JsonObject{["type"]="integer",["description"]="Width of one picture in pixels, 320 by default."})),true);
        Add("set_workspace","Show the user something in the editor window; nothing in the scene changes. Set: building the scene, without keys. Animate: motions, keys and curves. Cut: the film with cameras as pictures, shots and sounds. cameraPicture opens a picture beside the working view of Set and Animate; it is Off until somebody wants it, Large stands beside the 3D view. pictureSource Film makes it show the cut at the playhead, through the camera and in the state of each shot; Camera shows the active camera. shotId or filmTime goes to that shot with its camera and state; with Animate the timeline shows only its part of the scene and its camera is selected. time moves the playhead.",Fields("",("workspace",new JsonObject{["type"]="string",["enum"]=new JsonArray("Set","Animate","Cut")}),("cameraPicture",new JsonObject{["type"]="string",["enum"]=new JsonArray("Off","Small","Large")}),("pictureSource",new JsonObject{["type"]="string",["enum"]=new JsonArray("Camera","Film")}),("shotId",Text()),("filmTime",new JsonObject{["type"]="number",["description"]="Seconds from the beginning of the film."}),("time",SceneTime())),false);
        Add("select_item","Select an object or camera in the editor. Selecting a camera also makes it active.",Fields("id",("id",Text())),false);
        Add("set_playhead","Stop playback and move the editor playhead to time in seconds.",Fields("time",("time",Number())),false);
        Add("undo_edit","Undo the latest MCP batch if it is still the most recent edit. Pass its returned revision.",Fields("expectedRevision",("expectedRevision",Text())),false);
        Add("export_animated_scene","Export the full evaluated shot from the live project. Choose an unused absolute local filename ending in .glb, .gltf or .blend. The .blend format requires Blender on the editor machine. Returns a jobId; poll get_scene_export_status until completed or failed.",Fields("expectedRevision path",("expectedRevision",Text()),("path",Text())),false);
        Add("export_cut","Export the edited film. film: a new folder with every shot, cut.mp4 with the sounds, one film for each further pass, cut.wav and cut.edl. storyboard: a PDF with pictures and notes of the shots. edl: only the edit list. path is an unused absolute folder for film and an unused filename otherwise. Returns a jobId; poll get_scene_export_status.",Fields("expectedRevision path",("expectedRevision",Text()),("path",Text()),("format",new JsonObject{["type"]="string",["enum"]=new JsonArray("film","storyboard","edl"),["description"]="film is the default."}),("width",Type("integer")),("height",Type("integer")),("fps",Number()),("passes",Items(Text("color (default), depth, depth16, normal, segmentation, pose"))),("exportPng",new JsonObject{["type"]="boolean",["description"]="Also a PNG of every frame."})),false);
        Add("get_scene_export_status","Read progress and the result of the last animated 3D or cut export in this editor.",Fields("jobId",("jobId",Text())),true);
        Add("cancel_scene_export","Cancel an active animated scene or cut export. Query its status to confirm cancellation.",Fields("jobId",("jobId",Text())),false);
        var batchJobSchema = Fields("id",
            ("id",Text("Unique safe slug for this render job, e.g. 'master' or 'front'.")),
            ("cameraId",Text("Camera of the job. Not needed with shotId.")),("shotId",Text("Shot of the cut: its camera, state and part of the scene, unless the job says otherwise.")),
            ("frames",Items(Type("integer"))),
            ("times",Items(Number())),
            ("start",Number()),("end",Number()),
            ("fps",Number()),("width",Type("integer")),("height",Type("integer")),
            ("passes",Items(Text())),("depth16Bit",Type("boolean")),("autoFitDepth",Type("boolean")),
            ("depthNear",Number()),("depthFar",Number()),("poseOcclusionTolerance",Number()),
            ("includeNativeRigs",Type("boolean")),("exportPng",Type("boolean")),("exportMp4",Type("boolean")),
            ("aspectFit",Text("keep_width, keep_height, crop, or letterbox")),
            ("cameraSamples",Type("boolean")),("outputDirectory",Text()),("stateId",Text()),("hide",Items(Text())));
        Add("render_batch","Start an asynchronous batch render of multiple cameras, frames or intervals and control passes (color, depth, depth16, normal, segmentation, pose) from one live revision to disk. Validates revision, cameras, dimensions and file collisions before starting (overwrite defaults to false; skipCompleted resumes unfinished jobs and renders finished ones again when GoPrevis 0.33.0 to 0.34.6 drew their depth, masks or pose and a point light casts shadows, because those can be black). Single frames default to PNG without MP4. Returns jobId and writes batch-manifest.json with exact camera projection matrices and depth-to-metre formulas. Poll get_render_batch_status or cancel with cancel_render_batch.",Fields("expectedRevision outputDirectory jobs",
            ("expectedRevision",Text()),("outputDirectory",Text("Absolute local directory path.")),
            ("width",Type("integer")),("height",Type("integer")),("fps",Number()),
            ("passes",Items(Text())),("depth16Bit",Type("boolean")),("autoFitDepth",Type("boolean")),
            ("depthNear",Number()),("depthFar",Number()),("poseOcclusionTolerance",Number()),
            ("includeNativeRigs",Type("boolean")),("exportPng",Type("boolean")),("exportMp4",Type("boolean")),
            ("aspectFit",Text("keep_width, keep_height, crop, or letterbox")),
            ("cameraSamples",Type("boolean")),("overwrite",Type("boolean")),("skipCompleted",Type("boolean")),
            ("stateId",Text("State to render, or scene for the shared scene. Without it the working state.")),("hide",Items(Text("Object ID to leave out, or actors for all people and animals (the empty set)."))),
            ("jobs",Items(batchJobSchema))),false);
        Add("get_render_batch_status","Read progress, per-job status, output files and optional cameraSamples for a batch render job started by render_batch.",Fields("jobId",("jobId",Text()),("includeCameraSamples",Type("boolean"))),true);
        Add("cancel_render_batch","Cancel an active batch render job while preserving already completed files on disk and in batch-manifest.json.",Fields("jobId",("jobId",Text())),false);
        var namedPointSchema = Fields("name",("name",Text()),("objectId",Text()),("localPosition",XYZ()),("worldPosition",XYZ()),("position",XYZ()));
        Add("sample_scene","Evaluate exact world transforms (objects, optional bones and mesh parts) and camera projection matrices across explicit timestamps, frame indices or end-exclusive [start, end) intervals without rendering video. Shares exact SetTime evaluation with the renderer. Supply outputPath (absolute local .jsonl path) for large series.",Fields("",
            ("times",Items(Number())),("frames",Items(Type("integer"))),("start",Number()),("end",Number()),("fps",Number()),
            ("objectIds",Items(Text())),("cameraIds",Items(Text())),("namedPoints",Items(namedPointSchema)),
            ("width",Type("integer")),("height",Type("integer")),("aspectFit",Text("keep_width, keep_height, crop, or letterbox")),
            ("includeBounds",Type("boolean")),("includeBones",Type("boolean")),("boneNames",Items(Text())),
            ("includeParts",Type("boolean")),("partPaths",Items(Text())),
            ("stateId",Text()),("hide",Items(Text())),("outputPath",Text("Optional absolute local .jsonl path for large time-series.")),("overwrite",Type("boolean"))),true);
        var visibilityPointSchema = Fields("",("name",Text()),("position",XYZ()),("worldPosition",XYZ()),("objectId",Text()),("localPosition",XYZ()),("boneName",Text()),("partPath",Text()),("ignoreObjectIds",Items(Text())));
        var visibilityRaySchema = Fields("origin",("name",Text()),("origin",XYZ()),("direction",XYZ()),("target",XYZ()),("maxDistance",Number()),("ignoreObjectIds",Items(Text())));
        Add("query_visibility","Project world/object/bone points and trace first-hit rays against evaluated scene triangle geometry (including posed skeletons and alpha-cutout cards) to determine what is visible from one or more cameras and which object/part blocks view. Also evaluates whole-object visibility with optional pixel-exact ID pass coverage (includePixelCoverage=true).",Fields("",
            ("cameraId",Text()),("cameraIds",Items(Text())),("time",Number()),("times",Items(Number())),
            ("width",Type("integer")),("height",Type("integer")),("aspectFit",Text("keep_width, keep_height, crop, or letterbox")),
            ("points",Items(visibilityPointSchema)),("rays",Items(visibilityRaySchema)),("objectIds",Items(Text())),
            ("stateId",Text()),("hide",Items(Text())),("includePixelCoverage",Type("boolean")),("treatGlassAsOpaque",Type("boolean")),("selfToleranceMetres",Number())),true);
        Add("export_selection_project","Export selected objects, cameras, lights, environment settings and transitive dependencies (parents, links, camera tracking/movement targets) into a standalone portable .goprevis (+ .assets) or .goprevispack project without modifying the active project. Preserves world coordinates or applies an optional localOrigin/recenterToLocalOrigin shift, and records sourceId -> copyId provenance.",Fields("expectedRevision path",
            ("expectedRevision",Text()),("path",Text("Unused absolute local .goprevis or .goprevispack path.")),
            ("objectIds",Items(Text())),("cameraIds",Items(Text())),("activeCameraId",Text()),
            ("includeLights",Type("boolean")),("includeChildren",Type("boolean")),("includeCameraReferences",Type("boolean")),
            ("preserveIds",Type("boolean")),("recenterToLocalOrigin",Type("boolean")),("localOrigin",XYZ()),
            ("overwrite",Type("boolean"))),false);
        return new JsonObject {["tools"]=tools};
    }
}
