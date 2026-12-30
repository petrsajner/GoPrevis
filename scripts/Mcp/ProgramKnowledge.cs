using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace GoPrevis.Mcp;

internal static class ProgramKnowledge
{
    internal const string Instructions =
        "Use get_program_guide for GoPrevis capabilities, editing workflows, and the topic index. " +
        "Search or read the English manual with search_program_help and read_program_help. " +
        "Knowledge and tool discovery work before the editor starts. For local Python asset scripts, call get_python_environment for GoPrevis's checked virtual environment and interpreter path. " +
        "To model a set, write a script with its goprevis SDK (topic agent/python): shapes, curves and repeated parts without hand-made triangles, and later runs keep what the user changed by hand. Call check_scene before handing a set over. " +
        "Before editing, read get_scene for object IDs and the current revision. Inspect get_properties for exact channels. " +
        "For scene extensions scout top and reverse views with inspect_view. Read inspect_object for mesh paths, dimensions and source materials. Use copy_geometry to repeat details, extrude_profile for a planar outline, create_mesh for a custom 3D surface, create_image_plane for a textured panel in metres, or set_part_visibility and override_part_material to hide or re-texture individual parts without repacking GLBs. " +
        "Prefer native travel paths for characters and native orbit/follow/path controls for cameras. " +
        "The film is a list of shots: a camera, a part of the scene and a place in the order. Change one with add_shot, edit_shot, split_shot or remove_shot in apply_edits, look at the result with preview_cut, show it to the user with set_workspace (Cut) and export it with export_cut. Shot start and end are scene time; filmTime counts from the beginning of the film. " +
        "The window has three workspaces: Set builds the scene, Animate has motions, keys and curves on one time axis, Cut makes the film. set_workspace opens the one that shows the user what you did; cameraPicture Small or Large opens a picture beside the working view, pictureSource Film makes it show the cut at the playhead and Camera the active camera. " +
        "Use preview_frame for quick checks, render_batch for multi-camera/multi-pass disk renders with exact projection manifests, sample_scene for evaluated world transform and camera projection time series, query_visibility for geometry raycasting and pixel visibility, export_selection_project for portable local sub-scenes, and the project tools to save.";

    const string BaseUri = "goprevis://help/";
    const int DefaultPage = 6000;
    static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    static readonly Lazy<IReadOnlyDictionary<string, Topic>> Topics = new(LoadTopics);

    sealed record Topic(string Id, string Title, string Kind, string Source, string Body, string? CurrentNotice = null)
    {
        public string Uri => BaseUri + Id;
        public string Content => CurrentNotice is null ? Body : CurrentNotice + "\n\n" + Body;
        public object Summary() => new { id = Id, title = Title, kind = Kind, uri = Uri, source = Source, characters = Content.Length };
    }

    internal static JsonObject ListTools()
    {
        var list = EditorToolCatalog.List();
        var tools = (JsonArray)list["tools"]!;
        void Add(string name, string description, JsonObject properties, params string[] required) =>
            tools.Add(new JsonObject {
                ["name"] = name, ["description"] = description,
                ["inputSchema"] = new JsonObject {
                    ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false,
                    ["required"] = JsonSerializer.SerializeToNode(required)
                },
                ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["openWorldHint"] = false }
            });
        Add("get_program_guide", "Read the offline GoPrevis guide index, machine-readable tool and editing capabilities, and recommended workflows.", new());
        Add("get_python_environment", "Check the private Python virtual environment belonging to this GoPrevis MCP installation. Returns the verified interpreter path and the versions of NumPy, Pillow and the goprevis modelling SDK, which scripts run by it can import. Works with the editor closed.", new());
        Add("search_program_help", "Search manual chapters, animation workflows, agent recipes, archives and connection help. Returns ranked excerpts and topic IDs; does not start GoPrevis.",
            new() { ["query"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 256 },
                ["limit"] = Integer(1, 25, 8) }, "query");
        Add("read_program_help", "Read an offline topic by its index ID, e.g. manual/paths or agent/recipes. Follow nextOffset for longer text.",
            new() { ["id"] = new JsonObject { ["type"] = "string" },
                ["offset"] = Integer(0, int.MaxValue, 0), ["maxCharacters"] = Integer(256, 16000, DefaultPage) }, "id");
        return list;
    }

    static JsonObject Integer(int min, int max, int initial) =>
        new() { ["type"] = "integer", ["minimum"] = min, ["maximum"] = max, ["default"] = initial };

    internal static async Task<JsonNode> PythonEnvironmentAsync(JsonElement parameters, CancellationToken cancel, string? applicationDirectory = null)
    {
        if (parameters.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object && args.EnumerateObject().Any())
            return ToolResult("get_python_environment takes no arguments.", true);
        string appDirectory = string.IsNullOrWhiteSpace(applicationDirectory)
            ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", ".."))
            : Path.GetFullPath(applicationDirectory);
        var environment = await GoPrevisPython.CheckAsync(appDirectory, cancel).ConfigureAwait(false);
        return ToolResult(JsonSerializer.Serialize(environment, WireJson), false);
    }

    internal static bool TryCall(JsonElement parameters, out JsonNode result)
    {
        string? name = parameters.GetProperty("name").GetString();
        if (name is not ("get_program_guide" or "search_program_help" or "read_program_help"))
        {
            result = null!;
            return false;
        }
        var args = parameters.TryGetProperty("arguments", out var input) ? input : default;
        try
        {
            object payload = name switch {
                "get_program_guide" => Overview(),
                "search_program_help" => Search(StringArg(args, "query"), IntArg(args, "limit", 8, 1, 25)),
                _ => ReadTopic(StringArg(args, "id"), IntArg(args, "offset", 0, 0, int.MaxValue),
                    IntArg(args, "maxCharacters", DefaultPage, 256, 16000))
            };
            result = ToolResult(JsonSerializer.Serialize(payload, WireJson), false);
        }
        catch (ArgumentException ex) { result = ToolResult(ex.Message, true); }
        return true;
    }

    static JsonNode ToolResult(string text, bool error) => new JsonObject {
        ["isError"] = error, ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text })
    };

    static string StringArg(JsonElement args, string key)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var field) ||
            field.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(field.GetString()))
            throw new ArgumentException($"Provide a nonempty {key}.");
        return field.GetString()!.Trim();
    }

    static int IntArg(JsonElement args, string key, int initial, int min, int max)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty(key, out var field)) return initial;
        if (field.ValueKind != JsonValueKind.Number || !field.TryGetInt32(out int value) || value < min || value > max)
            throw new ArgumentException($"{key} must be an integer between {min} and {max}.");
        return value;
    }

    static object Overview()
    {
        var schemas = (JsonArray)EditorToolCatalog.List()["tools"]!;
        var edit = schemas.First(t => t!["name"]!.GetValue<string>() == "apply_edits")!;
        var forms = edit["inputSchema"]!["properties"]!["operations"]!["items"]!["oneOf"]!.AsArray();
        return new {
            product = "GoPrevis",
            version = typeof(ProgramKnowledge).Assembly.GetName().Version?.ToString(3),
            instructions = Instructions,
            coordinates = new { units = "metres", up = "+Y", cameraForward = "-Z", rotation = "Euler degrees", time = "shot seconds" },
            liveTools = schemas.Select(tool => new { name = tool!["name"], description = tool["description"] }),
            editOperations = forms.Select(form => new {
                op = form!["properties"]!["op"]!["const"],
                requiredFields = form["required"],
                fields = form["properties"]!.AsObject().Select(field => field.Key)
            }),
            exampleBatches = ExampleBatches(Topics.Value["agent/recipes"].Body),
            offlineTools = new[] { "get_program_guide", "search_program_help", "read_program_help", "get_python_environment" },
            editorWorkflows = new[] {
                new { topic = "manual/poses", workflow = "Interactive IK, move and rotate joints, save named static poses" },
                new { topic = "current/animation-editor", workflow = "Edit value/speed graphs, trim source clips, reuse named editable actions" },
                new { topic = "manual/format-reference", workflow = "Set shot aspect, FPS and viewport-only camera plates" },
                new { topic = "manual/interface", workflow = "Find your way in the window: Set, Animate and Cut, the tree, the library, the active camera and the menus" },
                new { topic = "manual/shots", workflow = "Cut the film in the Cut workspace: cameras as pictures, shots, notes, sounds and the export of the whole film" },
                new { topic = "manual/ai", workflow = "Use the optional in-app AI Director and its visual rehearsal" },
                new { topic = "manual/export", workflow = "Render MP4/PNG and synchronized depth, normal, instance mask and pose passes" }
            },
            workflowTopics = new { begin = "agent/recipes", python = "agent/python", build = "manual/build", paths = "manual/paths",
                motion = "manual/motions", cameras = "manual/camera-motion", files = "current/archive" },
            sourceEditions = "Each manual topic identifies its English user guide edition and chapter in the source field. The current reference topics and agent recipes provide additional workflows and command examples.",
            topics = Topics.Value.Values.Select(topic => topic.Summary())
        };
    }

    static IEnumerable<object> ExampleBatches(string walkthrough)
    {
        foreach (string section in walkthrough.Split("\n## ", StringSplitOptions.RemoveEmptyEntries))
        {
            var sample = Regex.Match(section, @"```json\s*(.*?)\s*```", RegexOptions.Singleline);
            if (!sample.Success) continue;
            yield return new {
                title = section.Split('\n', 2)[0],
                tool = "apply_edits",
                arguments = JsonNode.Parse(sample.Groups[1].Value)
            };
        }
    }

    internal static JsonNode ListResources() => new JsonObject {
        ["resources"] = JsonSerializer.SerializeToNode(Topics.Value.Values.Select(topic =>
            new { uri = topic.Uri, name = topic.Title, description = $"{topic.Kind} • {topic.Source}", mimeType = "text/markdown" }))
    };

    internal static JsonNode ReadResource(JsonElement parameters)
    {
        var uri = StringArg(parameters, "uri");
        if (!uri.StartsWith(BaseUri, StringComparison.Ordinal) || !Topics.Value.TryGetValue(uri[BaseUri.Length..], out var topic))
            throw new ArgumentException("Unknown GoPrevis help URI. Use resources/list to find a topic.");
        return new JsonObject { ["contents"] = new JsonArray(new JsonObject {
            ["uri"] = uri, ["mimeType"] = "text/markdown", ["text"] = topic.Content
        }) };
    }

    static object ReadTopic(string id, int offset, int maxCharacters)
    {
        if (!Topics.Value.TryGetValue(id, out var topic)) throw new ArgumentException("Unknown help topic. Use get_program_guide or search_program_help.");
        string text = topic.Content;
        if (offset > text.Length) throw new ArgumentException($"Offset exceeds the topic length of {text.Length} characters.");
        int end = (int)Math.Min(text.Length, (long)offset + maxCharacters);
        if (end < text.Length && char.IsLowSurrogate(text[end])) end--;
        return new { topic = topic.Summary(), offset, text = text[offset..end], nextOffset = end < text.Length ? (int?)end : null };
    }

    static object Search(string query, int limit)
    {
        if (query.Length > 256) throw new ArgumentException("Use a query of at most 256 characters.");
        var terms = Regex.Matches(query, @"[\p{L}\p{N}_]+").Select(match => match.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (terms.Length == 0) throw new ArgumentException("Use at least one searchable word.");
        var matches = new List<(Topic Topic, int Score, string Excerpt)>();
        foreach (var topic in Topics.Value.Values)
        {
            string[] paragraphs = topic.Content.Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
            int title = terms.Count(term => (topic.Id + " " + topic.Title).Contains(term, StringComparison.OrdinalIgnoreCase));
            int matched = terms.Count(term => topic.Content.Contains(term, StringComparison.OrdinalIgnoreCase));
            var best = paragraphs.Select(p => (Text: p, Hits: terms.Count(t => p.Contains(t, StringComparison.OrdinalIgnoreCase)),
                Exact: p.Contains(query, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(p => p.Hits).ThenByDescending(p => p.Exact).First();
            int score = title * 4 + matched * 3 + best.Hits * 5 + (best.Exact ? 6 : 0);
            if (score == 0) continue;
            string passage = Regex.Replace(best.Text, @"\s+", " ").Trim();
            int first = terms.Select(term => passage.IndexOf(term, StringComparison.OrdinalIgnoreCase))
                .Where(index => index >= 0).DefaultIfEmpty(0).Min();
            int from = Math.Max(0, first - 60);
            string excerpt = passage.Substring(from, Math.Min(340, passage.Length - from));
            matches.Add((topic, score, (from > 0 ? "…" : "") + excerpt + (from + excerpt.Length < passage.Length ? "…" : "")));
        }
        return new { query, total = matches.Count,
            results = matches.OrderByDescending(match => match.Score).ThenBy(match => match.Topic.Id, StringComparer.Ordinal)
                .Take(limit).Select(match => new { topic = match.Topic.Summary(), excerpt = match.Excerpt, currentNotice = match.Topic.CurrentNotice }) };
    }

    static IReadOnlyDictionary<string, Topic> LoadTopics()
    {
        var topics = new Dictionary<string, Topic>(StringComparer.Ordinal);
        void Markdown(string id, string title, string resource)
        {
            using var reader = new StreamReader(Embedded(resource));
            topics.Add(id, new Topic(id, title, id.StartsWith("agent/", StringComparison.Ordinal) ? "Agent workflow" : "Current reference",
                resource, reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim()));
        }
        Markdown("agent/recipes", "Direct a shot with MCP: door, curved walk, tracking and orbit", "Recipes.md");
        Markdown("agent/python", "Model a set with the Python SDK: shapes, curves, repeated parts and later changes", "Python.md");
        Markdown("current/connection", "Connect MCP clients and choose an editor", "Connection.md");
        Markdown("current/animated-export", "Export the animated shot to Blender or glTF", "AnimatedExport.md");
        Markdown("current/installation", "Install, update and uninstall on Windows", "Installation.md");
        Markdown("current/archive", "Portable scene archives, textures, source files and GLB interchange", "Archive.md");
        Markdown("current/animation-editor", "Dope sheet, graph, clips and saved editable actions", "Animation.md");
        using var xml = Embedded("Manual.xml");
        var guide = XDocument.Load(xml, LoadOptions.PreserveWhitespace).Root ?? throw new InvalidDataException("The bundled manual has no chapters.");
        int number = 0;
        foreach (var chapter in guide.Elements("chapter"))
        {
            string chapterId = chapter.Attribute("id")!.Value;
            string id = "manual/" + chapterId;
            string title = chapter.Attribute("title")!.Value;
            string? notice = chapterId switch {
                "mcp" or "agent-workshop" => "See agent/recipes for example command batches and get_program_guide for the tools supplied by this installation.",
                _ => null
            };
            var body = new StringBuilder().Append("# ").AppendLine(title).AppendLine();
            foreach (var block in chapter.Elements()) AppendBlock(body, block);
            topics.Add(id, new Topic(id, title, "User manual",
                $"English user guide {guide.Attribute("version")?.Value}, chapter {++number}", body.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Trim(), notice));
        }
        return topics;
    }

    static Stream Embedded(string name) => typeof(ProgramKnowledge).Assembly.GetManifestResourceStream("GoPrevis.Help." + name)
        ?? throw new InvalidDataException($"GoPrevis help resource {name} is missing.");

    static void AppendBlock(StringBuilder body, XElement block)
    {
        switch (block.Name.LocalName)
        {
            case "page": return;
            case "h2": body.Append("## ").AppendLine(block.Value); break;
            case "steps":
            case "ul":
                int i = 0;
                foreach (var li in block.Elements("li"))
                    body.Append(block.Name.LocalName == "steps" ? $"{++i}. " : "- ").AppendLine(li.Value);
                break;
            case "table":
                bool header = true;
                foreach (var row in block.Elements("row"))
                {
                    var cells = row.Elements("cell").Select(cell => cell.Value.Replace("|", "\\|", StringComparison.Ordinal)).ToArray();
                    body.Append("| ").Append(string.Join(" | ", cells)).AppendLine(" |");
                    if (header) body.Append("| ").Append(string.Join(" | ", cells.Select(_ => "---"))).AppendLine(" |");
                    header = false;
                }
                break;
            case "figure": body.Append("Figure: ").AppendLine(block.Attribute("caption")?.Value); break;
            case "diagram": body.AppendLine("Animation layers: blended source motion, body corrections, world travel along the path and object transform corrections."); break;
            case "filmstrip": body.AppendLine("The street flyover moves from the near sidewalk, across traffic, toward the pair outside the shop."); break;
            case "passes": body.AppendLine("The illustration compares synchronized color, depth, surface normals, object mask and pose guidance from one camera frame."); break;
            case "note":
            case "example": body.Append("**").Append(block.Attribute("title")?.Value).Append("** ").AppendLine(block.Value); break;
            default: body.AppendLine(block.Value); break;
        }
        body.AppendLine();
    }
}
