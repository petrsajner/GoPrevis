using Godot;
using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GoPrevis;

/// <summary>
/// A normal editable SpinBox with a bounded, linear scrub area over its arrows.
/// The overlay consumes arrow input so the native accelerating drag never starts.
/// With the text cursor in the number, the wheel and Up/Down change the digit behind the cursor.
/// </summary>
public partial class PrecisionSpinBox : SpinBox
{
    public double DragUnitsPerPixel { get; set; }
    public double ArrowStep { get; set; }
    public event Action? GestureStarted;
    public event Action? GestureEnded;
    ArrowSurface _arrows=null!;
    bool _pressed,_dragged,_gestureStarted,_up,_textEdited,_arrowDigit;
    float _travel;
    double _accumulator,_initial;
    internal Control ArrowControl=>_arrows;
    internal bool ArrowDragging=>_pressed;

    public override void _Ready()
    {
        _arrows=new ArrowSurface{Spin=this,Name="PrecisionArrows",MouseFilter=MouseFilterEnum.Stop,FocusMode=FocusModeEnum.None,MouseDefaultCursorShape=CursorShape.Vsize,TooltipText="Click for a small step. Drag up or down to adjust precisely. Alt: finer.\nClick into the number: the wheel, Up/Down and these arrows then change the digit behind the text cursor."};
        _arrows.AnchorLeft=1;_arrows.AnchorRight=1;_arrows.AnchorTop=0;_arrows.AnchorBottom=1;
        float width=18;if(HasThemeIcon("updown","SpinBox"))width=Math.Max(width,GetThemeIcon("updown","SpinBox").GetWidth());
        _arrows.OffsetLeft=-width;_arrows.OffsetRight=0;_arrows.OffsetTop=0;_arrows.OffsetBottom=0;
        _arrows.GuiInput+=ArrowInput;AddChild(_arrows);
        var entry=GetLineEdit();entry.TextChanged+=_=>{_textEdited=true;_digitOrder=null;};entry.TextSubmitted+=_=>_textEdited=false;
        entry.FocusExited+=()=>{_textEdited=_caretPlaced=false;_digitOrder=null;EndSteps();};
        // A number reached by Tab is selected, so that typing replaces it.
        entry.FocusEntered+=()=>{if(Input.IsKeyPressed(Key.Tab))Callable.From(()=>{if(entry.HasFocus())entry.SelectAll();}).CallDeferred();};
        entry.GuiInput+=EntryInput;Draw+=RestoreDigitCaret;
        VisibilityChanged+=()=>{if(!IsVisibleInTree()){FinishArrowGesture();EndSteps();}};
    }

    // ---- The digit behind the text cursor ----

    static readonly Regex Number=new(@"\d+(\.\d*)?|\.\d+");
    int? _digitOrder;
    string _digitText="";
    int _digitCaret;
    bool _digitBehind,_caretPlaced,_stepping,_restoreCaret;
    double _stepIdle;
    internal bool TextEdited=>_textEdited;
    internal static PrecisionSpinBox? Editing(Control? focus)=>focus is LineEdit line?line.GetParent() as PrecisionSpinBox:null;

    void EntryInput(InputEvent input)
    {
        var entry=GetLineEdit();
        if(input is InputEventMouseButton{Pressed:true} mouse)
        {
            if(mouse.ButtonIndex==MouseButton.Left){_caretPlaced=true;_digitOrder=null;}
            else if(mouse.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown&&entry.HasFocus()&&Editable)
            {StepDigit(mouse.ButtonIndex==MouseButton.WheelUp?1:-1,mouse.ShiftPressed,mouse.AltPressed);entry.AcceptEvent();}
            return;
        }
        if(input is not InputEventKey{Pressed:true} key||key.CtrlPressed||key.MetaPressed)return;
        if(key.Keycode is Key.Up or Key.Down)
        {if(Editable)StepDigit(key.Keycode==Key.Up?1:-1,key.ShiftPressed,key.AltPressed);entry.AcceptEvent();}
        else if(key.Keycode is Key.Left or Key.Right or Key.Home or Key.End)
        {_caretPlaced=true;_digitOrder=null;if(!entry.IsEditing()&&Editable){int caret=entry.CaretColumn;entry.Edit();entry.CaretColumn=Math.Min(caret,entry.Text.Length);}}
        else if(key.Keycode==Key.Escape)
        {entry.Text=Prefix+Value.ToString("0.###############",CultureInfo.InvariantCulture)+Suffix;_textEdited=false;entry.ReleaseFocus();entry.AcceptEvent();}
    }
    /// <summary>The power of ten of the digit behind the cursor; at the end of the number it is the last digit.</summary>
    int OrderAtCaret(out bool behind)
    {
        var entry=GetLineEdit();var number=Number.Match(entry.Text);behind=false;
        if(!number.Success)return Step>0?(int)Math.Floor(Math.Log10(Step)+1e-9):0;
        int end=number.Index+number.Length,dot=entry.Text.IndexOf('.',number.Index,number.Length);if(dot<0)dot=end;
        int at=Math.Clamp(entry.CaretColumn,number.Index,end);behind=at==end;if(behind)at--;
        if(at==dot)at=dot+1<end?dot+1:Math.Max(number.Index,dot-1);
        return at<dot?dot-1-at:dot-at;
    }
    internal void StepDigit(int direction,bool coarse=false,bool fine=false)
    {
        if(!Editable)return;var entry=GetLineEdit();
        // The digit stays the same even when the number gets shorter: 100 − 100 + 100 is 100 again.
        int order=_digitOrder is {} kept&&entry.Text==_digitText&&entry.CaretColumn==_digitCaret?kept:OrderAtCaret(out _digitBehind);
        if(_textEdited){Apply();_textEdited=false;}
        double before=Value,step=Math.Pow(10,order+(coarse?1:0)-(fine?1:0)),wanted=Math.Round(before+direction*step,12);
        if(Step>0&&Math.Abs(Mathf.Snapped(wanted,Step)-before)<Step*.5)wanted=before+direction*Step;
        SetGestureValue(ClampNumber(wanted));_stepping=true;_stepIdle=0;
        _digitOrder=order;_digitText=entry.Text;_digitCaret=entry.CaretColumn;_restoreCaret=true;QueueRedraw();
    }
    /// <summary>The native text follows the value when the field is drawn, and puts the cursor at the beginning.</summary>
    void RestoreDigitCaret()
    {
        if(!_restoreCaret||_digitOrder is not {} order)return;_restoreCaret=false;
        var entry=GetLineEdit();if(!entry.HasFocus())return;var number=Number.Match(entry.Text);if(!number.Success)return;
        int end=number.Index+number.Length,dot=entry.Text.IndexOf('.',number.Index,number.Length);if(dot<0)dot=end;
        int at=order>=0?dot-1-order:dot-order;if(_digitBehind)at++;
        entry.Deselect();entry.CaretColumn=Math.Clamp(at,number.Index,end);_digitText=entry.Text;_digitCaret=entry.CaretColumn;
    }
    /// <summary>Steps that follow each other are one change for Undo.</summary>
    internal void EndSteps()
    {
        if(!_stepping)return;_stepping=false;
        if(_gestureStarted&&!_pressed){_gestureStarted=false;GestureEnded?.Invoke();}
    }
    public override void _Process(double delta){if(_stepping&&(_stepIdle+=delta)>.7)EndSteps();}
    partial class ArrowSurface:Control
    {
        public PrecisionSpinBox Spin=null!;
        bool _lastEditable=true;
        public override void _Ready(){_lastEditable=Spin?.Editable??true;Resized+=QueueRedraw;VisibilityChanged+=QueueRedraw;}
        public override void _Draw()
        {
            DrawRect(new Rect2(Vector2.Zero,Size),new Color("25252b"));
            DrawLine(new Vector2(0,3),new Vector2(0,Size.Y-3),new Color("3c3b45"));
            float x=Size.X*.5f,y=Size.Y*.25f;Color color=Spin.Editable?new Color("c6c2d0"):new Color("696570");
            DrawPolyline(new[]{new Vector2(x-3,y+1),new Vector2(x,y-2),new Vector2(x+3,y+1)},color,1.3f,true);
            y=Size.Y*.75f;DrawPolyline(new[]{new Vector2(x-3,y-1),new Vector2(x,y+2),new Vector2(x+3,y-1)},color,1.3f,true);
        }
        public override void _Process(double delta)
        {
            if(Spin!=null&&_lastEditable!=Spin.Editable){_lastEditable=Spin.Editable;QueueRedraw();}
        }
    }
    void ArrowInput(InputEvent input)
    {
        if(input is InputEventMouseButton button)
        {
            _arrows.AcceptEvent();
            if(button.ButtonIndex!=MouseButton.Left)return;
            if(button.Pressed)
            {
                if(!Editable)return;FinishArrowGesture();
                var entry=GetLineEdit();
                // With the cursor in the number the arrows change its digit too, and the cursor stays.
                _arrowDigit=_caretPlaced&&entry.HasFocus();if(!_arrowDigit)EndSteps();
                if(_arrowDigit){}
                else if(_textEdited){Apply();_textEdited=false;}
                else
                {
                    // Range.Value and the native text refresh are not synchronous.
                    // Never re-apply a stale label after a programmatic value update.
                    // Focus exit may also submit text, so synchronize it first.
                    entry.Text=Prefix+Value.ToString("0.###############",CultureInfo.InvariantCulture)+Suffix;
                }
                if(!_arrowDigit)entry.ReleaseFocus();
                _pressed=true;_dragged=false;if(!_stepping)_gestureStarted=false;_travel=0;_up=button.Position.Y<_arrows.Size.Y*.5f;_initial=_accumulator=Value;
            }
            else FinishArrowGesture();
        }
        else if(input is InputEventMouseMotion motion&&_pressed)
        {ApplyArrowMotion(motion.Relative.Y,motion.AltPressed);_arrows.AcceptEvent();}
    }
    public override void _Input(InputEvent input)
    {
        if(_stepping&&!_pressed&&input is InputEventMouseButton{Pressed:true,ButtonIndex:MouseButton.Left or MouseButton.Right or MouseButton.Middle} press&&!GetGlobalRect().HasPoint(press.Position))EndSteps();
        if(!_pressed)return;
        if(input is InputEventMouseMotion motion)
        {ApplyArrowMotion(motion.Relative.Y,motion.AltPressed);GetViewport().SetInputAsHandled();}
        else if(input is InputEventMouseButton {ButtonIndex:MouseButton.Left,Pressed:false})
        {FinishArrowGesture();GetViewport().SetInputAsHandled();}
        else if(input is InputEventKey {Keycode:Key.Escape,Pressed:true})
        {if(_gestureStarted)Value=_initial;_dragged=true;FinishArrowGesture();GetViewport().SetInputAsHandled();}
    }
    void ApplyArrowMotion(float relativeY,bool fine)
    {
        if(!Editable){FinishArrowGesture();return;}
        if(!float.IsFinite(relativeY))return;
        _travel+=Math.Abs(relativeY);if(!_dragged&&_travel<2)return;_dragged=true;
        double units=DragUnitsPerPixel>0?DragUnitsPerPixel:Step<=.01?Step:Step*.5;
        units=Math.Max(.0000001,units)*(fine?.1:1);
        double previous=Value,desired=ClampNumber(_accumulator-relativeY*units);
        // Discard over-drag debt at either bound. An opposite pixel must work
        // immediately, including when the drag resolution is finer than Step.
        if(Step>0)
        {
            if(!AllowGreater&&previous>=MaxValue-Step*.01&&relativeY>0)desired=Math.Min(desired,MaxValue-Step);
            if(!AllowLesser&&previous<=MinValue+Step*.01&&relativeY<0)desired=Math.Max(desired,MinValue+Step);
        }
        _accumulator=ClampNumber(desired);SetGestureValue(_accumulator);
    }
    double ClampNumber(double value)
    {
        if(!AllowLesser)value=Math.Max(MinValue,value);if(!AllowGreater)value=Math.Min(MaxValue,value);return value;
    }
    void SetGestureValue(double desired)
    {
        if(!double.IsFinite(desired))return;
        double quantized=Step>0?Mathf.Snapped(desired,Step):desired;quantized=ClampNumber(quantized);
        if(Math.Abs(quantized-Value)<Math.Max(1e-12,Math.Abs(Step)*1e-7))return;
        if(!_gestureStarted){_gestureStarted=true;GestureStarted?.Invoke();}
        Value=desired;
        // An application may constrain the edited result (for example pinned
        // feet). Continue from that actual value rather than accumulating debt.
        if(Math.Abs(Value-quantized)>Math.Max(1e-9,Math.Abs(Step)*.01))_accumulator=Value;
    }
    void FinishArrowGesture()
    {
        if(!_pressed)return;
        if(!_dragged&&Editable&&_arrowDigit){_pressed=false;StepDigit(_up?1:-1);return;}
        if(!_dragged&&Editable){double step=ArrowStep>0?ArrowStep:Step;SetGestureValue(ClampNumber(Value+(_up?step:-step)));}
        _pressed=false;_dragged=false;
        _stepping=false;if(_gestureStarted){_gestureStarted=false;GestureEnded?.Invoke();}
    }
    public override void _Notification(int what)
    {
        if(what==NotificationWMWindowFocusOut){FinishArrowGesture();EndSteps();}
    }
    public override void _ExitTree(){_dragged=true;FinishArrowGesture();EndSteps();}
}
