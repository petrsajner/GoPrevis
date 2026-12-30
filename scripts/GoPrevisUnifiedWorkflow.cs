using Godot;
using System;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    Button _arrangeButton=null!,_moveToolButton=null!,_rotateToolButton=null!,_scaleToolButton=null!,_gizmoSpaceButton=null!,_gizmoSnapButton=null!,_inspectorBack=null!;
    bool _viewportToolbarCompact;
    Label _inspectorContext=null!;
    bool _arrangeDragging,_arrangeGestureStarted;
    Vector2 _arrangeMouse;
    Vector3 _arrangeNodeOrigin,_arrangePlaneOrigin,_arrangeNormal,_arrangePointerStart;
    Node3D? _arrangeNode;

    void SetTransformTool(TransformToolMode mode)
    {
        if(_poseEditing)StopPoseEditing();
        _transformTool=mode;
        ShowInspectorSection("Object");
        RefreshUnifiedWorkflow();
        Status(mode switch
        {
            TransformToolMode.Move=>"Move (W) · drag XYZ arrows or slide object across the floor.",
            TransformToolMode.Rotate=>"Rotate (E) · drag colored rings around the object.",
            TransformToolMode.Scale=>"Scale (R) · drag axis cubes · hold Ctrl for uniform scale.",
            _=>"Arrange (Q) · drag objects across the floor · hold Shift for full 3D gizmo."
        });
    }

    void ToggleGizmoSpace()
    {
        _gizmoLocalSpace=!_gizmoLocalSpace;
        RefreshUnifiedWorkflow();
        Status(_gizmoLocalSpace?"Transform axes: Local (aligned to object).":"Transform axes: World.");
    }

    void ToggleGizmoSnap()
    {
        _gizmoSnapEnabled=!_gizmoSnapEnabled;
        RefreshUnifiedWorkflow();
        Status(_gizmoSnapEnabled?"Snap enabled (0.25 m · 15° · 0.05 scale). Hold Ctrl to temporarily bypass.":"Snap off. Hold Ctrl while dragging to snap.");
    }

    Control BuildUnifiedViewportToolbar()
    {
        var normalStyle=CompactStyle(new Color("222228"),6,4);
        var hoverStyle=CompactStyle(new Color("303039"),6,4);
        var pressedStyle=CompactStyle(new Color("383045"),6,4);pressedStyle.BorderColor=new Color("706185");pressedStyle.SetBorderWidthAll(1);
        void ApplyCompact(Button b)
        {
            b.AddThemeFontSizeOverride("font_size",11);
            b.AddThemeStyleboxOverride("normal",normalStyle);
            b.AddThemeStyleboxOverride("hover",hoverStyle);
            b.AddThemeStyleboxOverride("pressed",pressedStyle);
        }
        Button ToolBtn(string text,string tip,Action onClick,bool toggle=true)
        {
            var b=Button(text,onClick,toggle);
            b.TooltipText=tip;
            ApplyCompact(b);
            return b;
        }
        _arrangeButton=ToolBtn("Arrange","Arrange (Q): drag any object directly across the floor plane. Hold Shift for full 3D gizmo.",()=>SetTransformTool(TransformToolMode.Arrange));
        _moveToolButton=ToolBtn("Move","Move (W): persistent X/Y/Z arrows. Dragging the body still slides on the floor.",()=>SetTransformTool(TransformToolMode.Move));
        _rotateToolButton=ToolBtn("Rotate","Rotate (E): persistent X/Y/Z rotation rings.",()=>SetTransformTool(TransformToolMode.Rotate));
        _scaleToolButton=ToolBtn("Scale","Scale (R): persistent axis scale cubes. Hold Ctrl for uniform scaling.",()=>SetTransformTool(TransformToolMode.Scale));
        _gizmoSpaceButton=ToolBtn("World","Toggle World / Local transform axes for Move and Rotate.",ToggleGizmoSpace,false);
        _gizmoSnapButton=ToolBtn("Snap","Toggle grid/angle snap (0.25 m / 15°). Hold Ctrl to temporarily invert.",ToggleGizmoSnap);
        _poseToolbarButton=ToolBtn("Pose","Adjust the figure at the playhead. Corrections are keyed above its existing motion.",()=>{if(_poseEditing){StopPoseEditing();ShowInspectorSection("Object");}else StartPoseEditing();});
        _drawPathButton.Text="Path";_drawPathButton.TooltipText="Draw a travel path on the ground for the selected object.";ApplyCompact(_drawPathButton);
        ApplyCompact(_finishPathButton);

        _workingViewButton=ToolBtn("Working view","Look around the scene freely (Numpad 0 switches).",()=>{if(_pilot)TogglePilot();else RefreshUnifiedWorkflow();});
        _viewportCameraButton=ToolBtn("Through camera","See and move the active camera (Numpad 0 switches).",()=>{if(!_pilot)TogglePilot();else RefreshUnifiedWorkflow();});
        _monitorButton=ToolBtn("Picture","A window with the film, or with what the active camera sees (M). The film shows every moment through the camera of its shot.",()=>{ToggleCameraMonitor();ArrangeCameraMonitor();});
        var viewMenu=(MenuButton)BuildViewportViewMenu();ApplyCompact(viewMenu);
        var sep1=new VSeparator();
        var bar=Row(_arrangeButton,_moveToolButton,_rotateToolButton,_scaleToolButton,_gizmoSpaceButton,_gizmoSnapButton,sep1,_poseToolbarButton,_drawPathButton,_finishPathButton,Space(),_workingViewButton,_viewportCameraButton,BuildCameraTools(),_monitorButton,viewMenu);
        bar.AddThemeConstantOverride("separation",2);
        RefreshUnifiedWorkflow();
        return bar;
    }
    void UpdateViewportToolbarCompact(float windowWidth)
    {
        bool compact=windowWidth<1320f||(_libraryExpanded&&windowWidth<1560f);
        if(compact==_viewportToolbarCompact&&_arrangeButton!=null)return;
        _viewportToolbarCompact=compact;
        int padX=compact?3:6;
        int fontSize=compact?10:11;
        var normal=CompactStyle(new Color("222228"),padX,4);
        var hover=CompactStyle(new Color("303039"),padX,4);
        var pressed=CompactStyle(new Color("383045"),padX,4);pressed.BorderColor=new Color("706185");pressed.SetBorderWidthAll(1);
        foreach(var b in new Button?[]{_arrangeButton,_moveToolButton,_rotateToolButton,_scaleToolButton,_gizmoSpaceButton,_gizmoSnapButton,_poseToolbarButton,_drawPathButton,_finishPathButton,_workingViewButton,_viewportCameraButton,_monitorButton,_viewportViewMenu})
        {
            if(b==null)continue;
            b.AddThemeFontSizeOverride("font_size",fontSize);
            b.AddThemeStyleboxOverride("normal",normal);
            b.AddThemeStyleboxOverride("hover",hover);
            b.AddThemeStyleboxOverride("pressed",pressed);
        }
        if(_arrangeButton!=null)_arrangeButton.Text=compact?"Q":"Arrange";
        if(_moveToolButton!=null)_moveToolButton.Text=compact?"W":"Move";
        if(_rotateToolButton!=null)_rotateToolButton.Text=compact?"E":"Rotate";
        if(_scaleToolButton!=null)_scaleToolButton.Text=compact?"R":"Scale";
        if(_poseToolbarButton!=null)_poseToolbarButton.Text=compact?"Pos":"Pose";
        if(_drawPathButton!=null)_drawPathButton.Text=compact?"Pth":"Path";
        if(_monitorButton!=null)_monitorButton.Text=compact?"Pic":"Picture";
        ShowCameraTools();
        RefreshUnifiedWorkflow();
        RefreshViewportViewMenu();
    }
    void RefreshUnifiedWorkflow()
    {
        if(_arrangeButton!=null)_arrangeButton.ButtonPressed=!_poseEditing&&_transformTool==TransformToolMode.Arrange;
        if(_moveToolButton!=null)_moveToolButton.ButtonPressed=!_poseEditing&&_transformTool==TransformToolMode.Move;
        if(_rotateToolButton!=null)_rotateToolButton.ButtonPressed=!_poseEditing&&_transformTool==TransformToolMode.Rotate;
        if(_scaleToolButton!=null)_scaleToolButton.ButtonPressed=!_poseEditing&&_transformTool==TransformToolMode.Scale;
        if(_gizmoSpaceButton!=null)_gizmoSpaceButton.Text=_gizmoLocalSpace?(_viewportToolbarCompact?"Loc":"Local"):(_viewportToolbarCompact?"Wld":"World");
        if(_gizmoSnapButton!=null){_gizmoSnapButton.ButtonPressed=_gizmoSnapEnabled;_gizmoSnapButton.Text=_viewportToolbarCompact?"Snp":"Snap";}
        if(_workingViewButton!=null&&_viewportCameraButton!=null)
        {
            _workingViewButton.SetPressedNoSignal(!_pilot);_viewportCameraButton.SetPressedNoSignal(_pilot);
            (_workingViewButton.Text,_viewportCameraButton.Text)=_viewportToolbarCompact?("Free","Camera"):("Working view","Through camera");
        }
        if(_drawPathButton!=null)_drawPathButton.Visible=_drawingPath||_selected!=null;
        if(_inspectorContext!=null)
        {
            _inspectorContext.Text=_inspectorSection switch{"Pose"=>"POSE CORRECTIONS","Motion"=>"MOTION CLIP","Path"=>"TRAVEL PATH",_=>_multiSelectedIds.Count>1?$"PROPERTIES · {_multiSelectedIds.Count} SELECTED":"PROPERTIES"};
            _inspectorBack.Visible=_inspectorSection!="Object";
        }
    }
    bool ArrangePlanePoint(Vector2 input,out Vector3 point)
    {
        var screen=ObjectGizmoToViewport(input);var origin=_editorCamera.PickRayOrigin(screen);var direction=_editorCamera.PickRayNormal(screen);float denominator=_arrangeNormal.Dot(direction);point=_arrangePlaneOrigin;
        if(Math.Abs(denominator)<.00001f)return false;float distance=_arrangeNormal.Dot(_arrangePlaneOrigin-origin)/denominator;if(distance<0)return false;point=origin+direction*distance;return point.IsFinite();
    }
    void BeginArrangeDrag(Vector2 mouse)
    {
        if(!SelectedGroupHasUnlocked){Status("Item is locked. Unlock it in SCENE to move.");return;}
        _arrangeNode=ObjectGizmoTarget;if(_arrangeNode==null)return;_playing=false;_play.Text="▶";
        _arrangeNodeOrigin=HasMultiObjectSelection?GroupSelectionPivotWorld():_arrangeNode.GlobalPosition;_arrangePlaneOrigin=_arrangeNodeOrigin;
        _arrangeNormal=Vector3.Up;_arrangeMouse=mouse;_arrangeDragging=ArrangePlanePoint(mouse,out _arrangePointerStart);_arrangeGestureStarted=false;
    }
    Entry? _pendingMultiNarrowTarget;
    Vector2 _pendingMultiNarrowPos;

    bool HasActiveTransformDrag => ObjectGizmoDragging || _arrangeDragging;

    internal bool CancelActiveTransformDrag()
    {
        if (!HasActiveTransformDrag) return false;
        bool hadGesture = _objectGizmoGestureStarted || _arrangeGestureStarted;
        string? objectId = _selected?.Data.Id, cameraId = _selectedCamera?.Id;
        var multiIds = _multiSelectedIds.ToList();
        _pendingMultiNarrowTarget = null;
        _objectGizmoGestureStarted = false;
        _objectGizmoDrag = ObjectGizmoOperation.None;
        _objectGizmoNode = null;
        _objectGizmoHover = ObjectGizmoOperation.None;
        _objectGizmoReadout = "";
        _arrangeDragging = false;
        _arrangeGestureStarted = false;
        _arrangeNode = null;
        EndMultiTransformCapture();
        _sceneTransformGesture = false;
        if (hadGesture && _documentStore.TryCancelLastUndo(out var preDrag))
        {
            Restore(preDrag.Document, "");
            _projectPath = preDrag.Path;
            RestoreInteractionSelection(objectId, cameraId, multiIds);
            RefreshHistoryControls();
            RefreshProjectDirtyState();
        }
        else
        {
            UpdateTransformFields();
            UpdateSelection();
        }
        Status("Transform cancelled.");
        return true;
    }

    bool HandleArrangeDrag(InputEvent input)
    {
        if(!_arrangeDragging)return false;
        if(input is InputEventMouseButton{ButtonIndex:MouseButton.Right,Pressed:true})
        {
            CancelActiveTransformDrag();
            _rmbMoved=true;_rmbPendingMenu=false;
            return true;
        }
        if(input is InputEventMouseButton{ButtonIndex:MouseButton.Left,Pressed:false})
        {
            EndArrangeDrag();
            return true;
        }
        if(input is not InputEventMouseMotion motion)return false;
        if(_arrangeNode==null||_arrangeNode!=ObjectGizmoTarget){_pendingMultiNarrowTarget=null;EndArrangeDrag();return true;}
        if(!_arrangeGestureStarted){if(motion.Position.DistanceTo(_arrangeMouse)<2)return true;_pendingMultiNarrowTarget=null;BeginSceneTransformGesture();BeginMultiTransformCapture();_arrangeGestureStarted=true;}
        if(ArrangePlanePoint(motion.Position,out var point))
        {
            var world=_arrangeNodeOrigin+point-_arrangePointerStart;world.Y=_arrangeNodeOrigin.Y;
            float snapStep=_gizmoSnapEnabled?.25f:.01f;
            if(ObjectGizmoSnapActive(motion.CtrlPressed))world=new Vector3(Mathf.Snapped(world.X,snapStep),_arrangeNodeOrigin.Y,Mathf.Snapped(world.Z,snapStep));
            if(HasMultiObjectSelection&&_multiDragActive)
            {
                ApplyMultiGroupTranslation(world-_arrangeNodeOrigin);
            }
            else
            {
                var parent=_arrangeNode.GetParentNode3D();SetSelectedTransformFromGizmo("Position",parent==null?world:parent.GlobalTransform.AffineInverse()*world);
            }
        }
        return true;
    }
    void EndArrangeDrag()
    {
        var narrow=_pendingMultiNarrowTarget;
        bool moved=_arrangeGestureStarted;
        _pendingMultiNarrowTarget=null;
        _arrangeDragging=false;_arrangeNode=null;EndMultiTransformCapture();
        if(_arrangeGestureStarted){_arrangeGestureStarted=false;EndSceneTransformGesture();}
        if(narrow!=null&&!moved&&_entries.Contains(narrow))
            Select(narrow);
    }
    Entry? PickArrangeObject(Vector2 input)
    {
        var picked=Pick(ObjectGizmoToViewport(input));if(picked!=null&&!IsEffectivelyLocked(picked)&&picked.Shown)return picked;
        // The visible selection box remains a usable grab surface, including
        // empty space between chair legs or inside a posed figure's bounds.
        if(_selected is {} selected&&!IsEffectivelyLocked(selected)&&selected.Shown)
        {
            var box=ProjectedActorBounds(selected);var point=ObjectGizmoToViewport(input);
            if(box.Grow(5).HasPoint(point))return selected;
        }
        return _entries.Where(e=>!IsEffectivelyLocked(e)&&e.Shown&&ProjectedActorBounds(e).HasPoint(ObjectGizmoToViewport(input))).OrderBy(e=>e.Node.GlobalPosition.DistanceSquaredTo(_editorCamera.GlobalPosition)).FirstOrDefault();
    }
}
