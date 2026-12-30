using Godot;
using System.Linq;

namespace GoPrevis;

/// <summary>
/// A shortcut belongs to the panel under the mouse. When a key is pressed there, the panel takes the keyboard first, so what was clicked last elsewhere does not answer instead.
/// </summary>
public partial class GoPrevisApp
{
    enum ShortcutPlace { None, View, Time, Tree }
    Control? _timeFocus;

    /// <summary>Text is being written. A number that was confirmed by Enter keeps the focus, but the keys are free again.</summary>
    bool Typing => GetViewport().GuiGetFocusOwner() is TextEdit || GetViewport().GuiGetFocusOwner() is LineEdit line && line.IsEditing();

    ShortcutPlace PlaceUnderMouse()
    {
        if (GetViewport().GuiGetHoveredControl() is not { } at) return ShortcutPlace.None;
        bool Inside(Control? panel) => panel != null && panel.IsVisibleInTree() && (panel == at || panel.IsAncestorOf(at));
        return Inside(_viewRow) ? ShortcutPlace.View : !SetMode && Inside(_layoutTimelinePane) ? ShortcutPlace.Time : Inside(_layoutOutlinerSection) ? ShortcutPlace.Tree : ShortcutPlace.None;
    }

    void RememberTimeFocus(Control focus) { if (focus is not LineEdit && _animationWorkspace?.IsAncestorOf(focus) == true) _timeFocus = focus; }

    /// <summary>Runs before every other handler of keys. True when the key is used up.</summary>
    bool GiveKeyToPlace(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true } key || key.Keycode is Key.Ctrl or Key.Shift or Key.Alt or Key.Meta || _exportBusy || _aiBusy || Descendants(this).OfType<Window>().Any(w => w.Visible)) return false;
        bool command = key.CtrlPressed || key.MetaPressed; var place = PlaceUnderMouse(); var number = PrecisionSpinBox.Editing(GetViewport().GuiGetFocusOwner());
        if (Typing)
        {
            if (command && !key.AltPressed && !key.Echo && key.Keycode == Key.S) { if (key.ShiftPressed) SaveProjectAs(); else SaveProject(); return true; }
            if (number == null) return false;
            // Undo belongs to the text only while something is typed in it.
            if (command && !number.TextEdited && key.Keycode is Key.Z or Key.Y) { number.EndSteps(); if (key.Keycode == Key.Y || key.ShiftPressed) Redo(); else Undo(); return true; }
            // No letter is part of a number: over another panel it is a shortcut and the number is done.
            if (command || place == ShortcutPlace.None || !(key.Keycode is >= Key.A and <= Key.Z or Key.Space or >= Key.F1 and <= Key.F12)) return false;
            // The field itself takes the text over only after this key has been handled.
            if (number.TextEdited) number.Apply(); GetViewport().GuiReleaseFocus();
        }
        var focus = GetViewport().GuiGetFocusOwner();
        // Up and Down of a number work as long as it is the one in focus.
        if (number != null && focus != null && key.Keycode is Key.Up or Key.Down or Key.Left or Key.Right or Key.Tab or Key.Enter or Key.KpEnter) return false;
        switch (place)
        {
            case ShortcutPlace.View: if (focus != null) GetViewport().GuiReleaseFocus(); break;
            case ShortcutPlace.Tree: if (focus != _outliner) _outliner.GrabFocus(); break;
            case ShortcutPlace.Time:
                if (focus != null && _animationWorkspace!.IsAncestorOf(focus) && focus is not LineEdit) break;
                Control body = _animationWorkspaceMode == "Graph" ? _animationGraph! : _animationWorkspaceMode == "Clips" ? _timeline : _animationDope!;
                if (_timeFocus != null && IsInstanceValid(_timeFocus) && _timeFocus.IsVisibleInTree()) body = _timeFocus; if (body.IsVisibleInTree()) body.GrabFocus(); break;
        }
        return false;
    }
}
