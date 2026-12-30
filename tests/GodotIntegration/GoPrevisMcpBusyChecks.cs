using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>What stops an agent's command and what does not: a tooltip, a field after Enter, a field with a cursor, a menu, a dialog, a mouse button.</summary>
    async Task RunMcpBusyChecksAndQuit()
    {
        int checks = 0;
        void Check(bool condition, string label) { Require(condition, "MCP busy: " + label); checks++; GD.Print("PASS " + label); }
        async Task Frames(int count = 3) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task<string?> Refused(string tool, object args)
        {
            var result = await HandleMcpRequest("tools/call", JsonSerializer.SerializeToElement(new { name = tool, arguments = args }), CancellationToken.None);
            return result["isError"]?.GetValue<bool>() == true ? result["content"]![0]!["text"]!.GetValue<string>() : null;
        }
        Task<string?> Edit() => Refused("set_playhead", new { time = 0.0 });
        var field = new LineEdit { Text = "5", Position = new Vector2(300, 300), Size = new Vector2(200, 30), TooltipText = "A tip that stays while the mouse rests", TopLevel = true, ZIndex = 100 };
        try
        {
            NewSceneCore(); AddChild(field); await Frames();
            Check(await Edit() == null, "an idle editor takes commands");

            if (DisplayServer.GetName() != "headless") // Without a window there is no mouse and no tooltip.
            {
                var over = field.GetGlobalRect().GetCenter(); Window? tip = null; var wait = Stopwatch.StartNew();
                while (tip == null && wait.Elapsed.TotalSeconds < 5)
                {
                    if (GetViewport().GuiGetHoveredControl() != field) GetViewport().PushInput(new InputEventMouseMotion { Position = over, GlobalPosition = over, Relative = Vector2.One }, true);
                    await Frames(1); tip = Descendants(this).OfType<Window>().FirstOrDefault(w => w.Visible);
                }
                Check(tip is PopupPanel && Descendants(tip!).OfType<Label>().Any(l => l.Text == field.TooltipText), "the tooltip is there");
                Check(await Edit() == null && tip!.Visible, "a tooltip does not stop a command");
                string project = ProjectSettings.GlobalizePath("res://output/mcp-busy-checks/" + Guid.NewGuid().ToString("N")[..10] + "/Busy.goprevis"); Directory.CreateDirectory(Path.GetDirectoryName(project)!);
                string? saving = await Refused("save_project_as", new { path = project, expectedRevision = McpDocumentRevision() });
                Check(saving == null, "nor saving a project: " + saving);
                field.TooltipText = ""; tip!.Hide(); await Frames();
            }

            field.GrabFocus(); field.Edit(); await Frames(); field.Text = "7";
            Check(McpObstacle(false, false, true)?.Contains("typing in a text field") == true && field.IsEditing(), "a field being edited is left alone");
            Check(field.Text == "7" && await Refused("get_scene", new { limit = 1 }) == null, "its text stays and reading works");
            field.GrabFocus(); field.Edit(); await Frames();
            Check(McpObstacle(false, false, false) == null && !field.HasFocus() && field.Text == "7", "a field left open by somebody who went to another program takes its text and gives way");
            field.GrabFocus(); field.Unedit(); await Frames();
            Check(field.HasFocus() && await Edit() == null, "a field that only kept the focus does not stop a command");
            field.ReleaseFocus();

            var dialog = new AcceptDialog { Title = "Rename shot" }; AddChild(dialog); dialog.PopupCentered(); await Frames();
            string? open = await Edit(); dialog.Hide(); Check(open?.Contains("editor is busy") == true && open.Contains("\"Rename shot\""), "a dialog stops it and is named: " + open);
            var menu = new PopupMenu(); menu.AddItem("Item"); AddChild(menu); menu.Popup(new Rect2I(100, 100, 100, 40)); await Frames();
            open = await Edit(); menu.Hide(); Check(open?.Contains("a menu is open") == true, "a menu too");
            dialog.QueueFree(); menu.QueueFree(); await Frames();
            _middleDown = true; open = await Edit(); _middleDown = false; Check(open?.Contains("mouse button") == true, "so does a held mouse button");
            Check(await Edit() == null, "and then commands work again");
            GD.Print($"MCP_BUSY_PASSED {checks} checks"); GetTree().Quit(0);
        }
        catch (Exception e) { GD.PushError("MCP_BUSY_FAILED " + e); GetTree().Quit(1); }
        finally { field.QueueFree(); }
    }
}
