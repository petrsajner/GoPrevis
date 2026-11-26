using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace GoPrevis;

public partial class GoPrevisApp
{
    Button? _undoButton, _redoButton;
    HBoxContainer BuildHistoryControls()
    {
        _undoButton=Button("↶ Undo",()=>{GetViewport().GuiReleaseFocus();Undo();});
        _redoButton=Button("↷ Redo",()=>{GetViewport().GuiReleaseFocus();Redo();});
        _undoButton.TooltipText="Undo the last edit (Ctrl+Z)";
        _redoButton.TooltipText="Redo the last undone edit (Ctrl+Shift+Z or Ctrl+Y)";
        var controls=Row(_undoButton,_redoButton);controls.AddThemeConstantOverride("separation",3);
        RefreshHistoryControls();return controls;
    }
    void RefreshHistoryControls()
    {
        if(_undoButton!=null)_undoButton.Disabled=_undo.Count==0||IsBusy;
        if(_redoButton!=null)_redoButton.Disabled=_redo.Count==0||IsBusy;
    }
    void StopHistoryPlayback()=>SetPlaying(false);
}
