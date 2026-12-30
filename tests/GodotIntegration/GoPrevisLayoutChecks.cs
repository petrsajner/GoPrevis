using Godot;
using System;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    /// <summary>Geometry-level checks for automated desktop layout validation.</summary>
    public async Task<int> RunResponsiveLayoutChecks()
    {
        var window = GetWindow(); var originalSize = window.Size; var originalMode = window.Mode; bool originalLibraryExpanded = _libraryExpanded; int checks = 0;
        try
        {
            _libraryExpanded = false; _layoutBreakpoint = -1; window.Mode = Window.ModeEnum.Windowed;
            foreach (var size in new[] { new Vector2I(1280, 800), new Vector2I(1920, 1080), new Vector2I(2560, 1440) })
            {
                window.Size = new Vector2I((int)Math.Round(size.X * window.ContentScaleFactor), (int)Math.Round(size.Y * window.ContentScaleFactor)); ApplyResponsiveLayout(); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); ApplyResponsiveLayout();
                void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException($"Layout {size}: {label}"); checks++; }
                var actual = GetViewportRect().Size; var scene = _sceneContainer.GetGlobalRect();
                Check(Math.Abs(actual.X - size.X) < 2 && Math.Abs(actual.Y - size.Y) < 2, "viewport tracks window pixels rather than a stretched fixed canvas");
                Check(_layoutHeader.Size.Y <= 46, "header stays compact instead of scaling with resolution");
                Check(_play.Size.Y <= 36, "play button stays desktop sized");
                // The scene tree stays next to an open library, so the view is measured with both and with the tree alone.
                bool both = _layoutTreeDock.Visible && _layoutLibraryDock.Visible;
                Check(scene.Size.X >= actual.X * (actual.X < 1500 ? .43f : both ? .48f : .60f), $"3D view receives available horizontal space ({scene.Size.X:0} of {actual.X:0}, tree and library {both})");
                if (both)
                {
                    string category = _category; ShowCategory("Outliner"); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    Check(_sceneContainer.Size.X >= actual.X * .60f, $"3D view receives the space of a closed library ({_sceneContainer.Size.X:0} of {actual.X:0})");
                    ShowCategory(category); for (int i = 0; i < 4; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
                Check(scene.Size.Y >= actual.Y * .46f, "3D view retains useful height");
                Check(_layoutInspectorDock.GetGlobalRect().End.X <= actual.X + 2, "inspector remains in bounds");
                Check(_layoutLibraryDock.Size.X < actual.X * .25f, "library is a compact side dock");
                Check(scene.Position.X >= 0 && scene.End.X <= actual.X + 2, "viewport remains inside window");
                GD.Print($"LAYOUT_METRICS window={size.X}x{size.Y} header={_layoutHeader.Size.Y:0} button={_play.Size.Y:0} scene={scene.Size.X:0}x{scene.Size.Y:0} library={_layoutLibraryDock.Size.X:0} inspector={_layoutInspectorDock.Size.X:0}");
            }
            GD.Print("RESPONSIVE_LAYOUT_OK checks=" + checks); return checks;
        }
        finally { _libraryExpanded = originalLibraryExpanded; _layoutBreakpoint = -1; window.Size = originalSize; window.Mode = originalMode; ApplyResponsiveLayout(); }
    }
}
