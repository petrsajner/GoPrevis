using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    sealed class ObjectMaterialState
    {
        public MeshInstance3D Mesh=null!;
        public string PartPath="";
        public bool OriginalVisible=true;
        public Material? OriginalOverride;
        public Material?[] OriginalSurfaces=Array.Empty<Material?>();
        public readonly List<Material> Tints=new();
        public readonly List<(BaseMaterial3D Material,float Alpha,BaseMaterial3D.TransparencyEnum Transparency)> TintBases=new();
    }
    sealed class ObjectAppearanceState
    {
        public Node3D Root=null!;
        public readonly List<ObjectMaterialState> Meshes=new();
        public Label3D Label=null!;
        public float[]? AppliedColor;
        public float AppliedOpacity=1;
        public string AppliedPartOverridesHash="";
    }
    readonly Dictionary<string,ObjectAppearanceState> _objectAppearanceStates=new(StringComparer.Ordinal);
    VBoxContainer _objectAppearancePanel=null!,_objectMaterialControls=null!;
    CheckButton _objectShowLabel=null!;
    ColorPickerButton _objectColor=null!;
    LineEdit _objectColorHex=null!;
    Button _objectOriginalColor=null!,_objectMaterialHeader=null!;
    SpinBox? _objectOpacity;
    bool _objectColorGesture,_objectMaterialExpanded=true;

    static Color? AppearanceColor(ObjectAppearanceData data)
    {
        if(!float.IsFinite(data.Opacity)||data.Opacity<0||data.Opacity>1)throw new FormatException("Object opacity must be between zero and one.");
        var value=data.ColorOverride;
        if(value==null)return null;
        if(value.Length!=3||value.Any(v=>!float.IsFinite(v)||v<0||v>1))throw new FormatException("Object color must contain three RGB values between zero and one.");
        return new Color(value[0],value[1],value[2],1);
    }
    static bool SameAppearanceColor(float[]? a,float[]? b)=>a==null?b==null:b!=null&&a.Length==b.Length&&a.Zip(b).All(pair=>Math.Abs(pair.First-pair.Second)<.000001f);

    ObjectAppearanceState EnsureObjectAppearanceState(Entry entry)
    {
        if(_objectAppearanceStates.TryGetValue(entry.Data.Id,out var state)&&GodotObject.IsInstanceValid(state.Root)&&state.Root==entry.Node)return state;
        if(state!=null)ReleaseObjectAppearanceState(state);
        state=new ObjectAppearanceState{Root=entry.Node};
        foreach(var mesh in Descendants(entry.Node).OfType<MeshInstance3D>().Where(m=>m.Mesh!=null))
        {
            var materials=new ObjectMaterialState{Mesh=mesh,PartPath=entry.Node.GetPathTo(mesh).ToString(),OriginalVisible=mesh.Visible,OriginalOverride=mesh.MaterialOverride,OriginalSurfaces=Enumerable.Range(0,mesh.GetSurfaceOverrideMaterialCount()).Select(mesh.GetSurfaceOverrideMaterial).ToArray()};state.Meshes.Add(materials);
        }
        state.Label=new Label3D{Name="ObjectLabel",Text=entry.Data.Name,Layers=StudioCameraRig.EditorLayer,FontSize=32,OutlineSize=6,PixelSize=.00045f,FixedSize=true,Billboard=BaseMaterial3D.BillboardModeEnum.Enabled,NoDepthTest=false,Modulate=new Color("eeeaf5"),OutlineModulate=new Color("121216"),TopLevel=true};
        entry.Node.AddChild(state.Label);_objectAppearanceStates[entry.Data.Id]=state;return state;
    }
    static void RestoreObjectMaterials(ObjectAppearanceState state)
    {
        foreach(var material in state.Meshes)
        {
            if(GodotObject.IsInstanceValid(material.Mesh))
            {
                material.Mesh.Visible=material.OriginalVisible;
                material.Mesh.MaterialOverride=material.OriginalOverride;
                for(int i=0;i<material.OriginalSurfaces.Length;i++)material.Mesh.SetSurfaceOverrideMaterial(i,material.OriginalSurfaces[i]);
            }
            foreach(var tint in material.Tints)tint.Dispose();material.Tints.Clear();material.TintBases.Clear();
        }
    }
    static void ReleaseObjectAppearanceState(ObjectAppearanceState state)
    {
        RestoreObjectMaterials(state);if(GodotObject.IsInstanceValid(state.Label))state.Label.QueueFree();
    }
    void ClearObjectAppearanceStates()
    {
        foreach(var state in _objectAppearanceStates.Values)ReleaseObjectAppearanceState(state);_objectAppearanceStates.Clear();
    }
    static string PartOverridesHash(List<PartOverrideData>? overrides) =>
        overrides == null || overrides.Count == 0 ? "" : System.Text.Json.JsonSerializer.Serialize(overrides);
    static bool HasPartMaterialChange(PartOverrideData ov) =>
        !string.IsNullOrWhiteSpace(ov.AlbedoTexturePath) || ov.AlbedoColor != null || ov.Unshaded.HasValue ||
        ov.DoubleSided.HasValue || !string.IsNullOrWhiteSpace(ov.AlphaMode) || ov.Roughness.HasValue ||
        ov.Metallic.HasValue || ov.UvScale != null || ov.UvOffset != null;
    BaseMaterial3D BuildPartOverrideMaterial(Material? source, PartOverrideData ov)
    {
        BaseMaterial3D mat = source is BaseMaterial3D existing ? (BaseMaterial3D)existing.Duplicate() : new StandardMaterial3D { Roughness = 0.85f };
        mat.ResourceName = "GoPrevis part override";
        // The part keeps its other settings while its image is missing; the missing files dialog offers to find it.
        if (AssetLocator.Exists(ov.AlbedoTexturePath))
        {
            using var img = Image.LoadFromFile(AssetLocator.Locate(ov.AlbedoTexturePath!));
            if (img == null || img.IsEmpty()) _unreadableImages.Add(ov.AlbedoTexturePath!);
            else
            {
                _unreadableImages.Remove(ov.AlbedoTexturePath!);
                mat.AlbedoTexture = ImageTexture.CreateFromImage(img);
                if (ov.AlbedoColor == null) mat.AlbedoColor = Colors.White;
            }
        }
        if (ov.AlbedoColor is { Length: >= 3 } col)
            mat.AlbedoColor = new Color(col[0], col[1], col[2], col.Length >= 4 ? col[3] : 1f);
        if (ov.Unshaded.HasValue)
            mat.ShadingMode = ov.Unshaded.Value ? BaseMaterial3D.ShadingModeEnum.Unshaded : BaseMaterial3D.ShadingModeEnum.PerPixel;
        if (ov.DoubleSided.HasValue)
            mat.CullMode = ov.DoubleSided.Value ? BaseMaterial3D.CullModeEnum.Disabled : BaseMaterial3D.CullModeEnum.Back;
        if (!string.IsNullOrWhiteSpace(ov.AlphaMode))
        {
            mat.Transparency = ov.AlphaMode.Trim().ToLowerInvariant() switch
            {
                "alpha" => BaseMaterial3D.TransparencyEnum.Alpha,
                "scissor" => BaseMaterial3D.TransparencyEnum.AlphaScissor,
                _ => BaseMaterial3D.TransparencyEnum.Disabled
            };
        }
        if (ov.Roughness.HasValue) mat.Roughness = Mathf.Clamp(ov.Roughness.Value, 0f, 1f);
        if (ov.Metallic.HasValue) mat.Metallic = Mathf.Clamp(ov.Metallic.Value, 0f, 1f);
        if (ov.UvScale is { Length: 2 } uvs) mat.Uv1Scale = new Vector3(uvs[0], uvs[1], 1f);
        if (ov.UvOffset is { Length: 2 } uvo) mat.Uv1Offset = new Vector3(uvo[0], uvo[1], 0f);
        return mat;
    }
    static BaseMaterial3D ObjectTintMaterial(Material? source,Color? color)
    {
        BaseMaterial3D tint=source is BaseMaterial3D material?(BaseMaterial3D)material.Duplicate():new StandardMaterial3D{Roughness=.8f};
        tint.ResourceName="GoPrevis appearance";if(color is {} chosen){tint.AlbedoTexture=null;tint.AlbedoColor=chosen;}return tint;
    }
    bool ObjectAppearanceNeedsUpdate(Entry entry)=>!_objectAppearanceStates.TryGetValue(entry.Data.Id,out var state) ? entry.Data.Appearance.ColorOverride!=null || entry.Data.Appearance.Opacity<.9999f || (entry.Data.Appearance.PartOverrides?.Count ?? 0) > 0 :
        (!SameAppearanceColor(state.AppliedColor,entry.Data.Appearance.ColorOverride)||Math.Abs(state.AppliedOpacity-entry.Data.Appearance.Opacity)>1e-6||state.AppliedPartOverridesHash!=PartOverridesHash(entry.Data.Appearance.PartOverrides));
    void ApplyObjectAppearance(Entry entry)
    {
        entry.Data.Appearance??=new();var color=AppearanceColor(entry.Data.Appearance);
        string partHash=PartOverridesHash(entry.Data.Appearance.PartOverrides);
        if(color==null && entry.Data.Appearance.Opacity>=.9999f && partHash.Length==0 && !(_sceneSettings.ObjectLabelsVisible && entry.Data.Appearance.ShowLabel)
            && !_objectAppearanceStates.ContainsKey(entry.Data.Id)) return;
        var state=EnsureObjectAppearanceState(entry);
        float opacity=entry.Data.Appearance.Opacity;
        if(IsNullHelperKind(entry.Data.Kind)){RefreshObjectLabel(entry,state);return;}
        if(!SameAppearanceColor(state.AppliedColor,entry.Data.Appearance.ColorOverride)||(state.AppliedOpacity<.9999f)!=(opacity<.9999f)||state.AppliedPartOverridesHash!=partHash)
        {
            RestoreObjectMaterials(state);
            if(entry.Data.Appearance.PartOverrides is { Count: > 0 } partOverrides)
            {
                foreach(var ov in partOverrides)
                {
                    var targets = state.Meshes.Where(m => GodotObject.IsInstanceValid(m.Mesh) && m.Mesh.Mesh != null && SamePart(entry.Data, m.PartPath, ov.PartPath));
                    foreach(var mState in targets)
                    {
                        if(ov.Hidden.HasValue) mState.Mesh.Visible = !ov.Hidden.Value;
                        if(HasPartMaterialChange(ov))
                        {
                            int count = mState.Mesh.Mesh.GetSurfaceCount();
                            if(mState.Mesh.MaterialOverride != null) mState.Mesh.MaterialOverride = null;
                            int start = ov.SurfaceIndex ?? 0;
                            int end = ov.SurfaceIndex.HasValue ? Math.Min(count, ov.SurfaceIndex.Value + 1) : count;
                            for(int s = Math.Max(0, start); s < end; s++)
                            {
                                var src = mState.Mesh.GetActiveMaterial(s);
                                var custom = BuildPartOverrideMaterial(src, ov);
                                mState.Tints.Add(custom);
                                mState.TintBases.Add((custom, custom.AlbedoColor.A, custom.Transparency));
                                mState.Mesh.SetSurfaceOverrideMaterial(s, custom);
                            }
                        }
                    }
                }
            }
            if(color!=null||opacity<.9999f)
            {
                foreach(var material in state.Meshes)
                {
                    if(!GodotObject.IsInstanceValid(material.Mesh)||material.Mesh.Mesh==null)continue;
                    if(material.Mesh.MaterialOverride!=null)
                    {
                        var tint=ObjectTintMaterial(material.Mesh.MaterialOverride,color);material.Tints.Add(tint);material.TintBases.Add((tint,tint.AlbedoColor.A,tint.Transparency));material.Mesh.MaterialOverride=tint;
                    }
                    else for(int i=0;i<material.Mesh.Mesh.GetSurfaceCount();i++)
                    {
                        var source=material.Mesh.GetSurfaceOverrideMaterial(i) ?? material.Mesh.Mesh.SurfaceGetMaterial(i);
                        var tint=ObjectTintMaterial(source,color);material.Tints.Add(tint);material.TintBases.Add((tint,tint.AlbedoColor.A,tint.Transparency));material.Mesh.SetSurfaceOverrideMaterial(i,tint);
                    }
                }
            }
            state.AppliedColor=entry.Data.Appearance.ColorOverride?.ToArray();
            state.AppliedPartOverridesHash=partHash;
        }
        foreach(var material in state.Meshes)foreach(var value in material.TintBases)
        {var albedo=value.Material.AlbedoColor;albedo.A=value.Alpha*opacity;value.Material.AlbedoColor=albedo;value.Material.Transparency=opacity<.9999f?BaseMaterial3D.TransparencyEnum.Alpha:value.Transparency;}
        state.AppliedOpacity=opacity;
        RefreshObjectLabel(entry,state);
    }
    void RefreshObjectLabel(Entry entry,ObjectAppearanceState state)
    {
        if(!GodotObject.IsInstanceValid(state.Label))return;
        bool visible=entry.Node.IsVisibleInTree()&&_sceneSettings.ObjectLabelsVisible&&(entry.Data.Appearance?.ShowLabel??true);
        state.Label.Visible=visible;state.Label.Text=entry.Data.Name;
        if(!visible)return;
        var local=entry.Node is RiggedActor actor?actor.GetPreparedPoseBounds():PropFactory.CalculateBounds(entry.Node);var minimum=Vector3.One*float.PositiveInfinity;var maximum=Vector3.One*float.NegativeInfinity;
        for(int i=0;i<8;i++){var point=entry.Node.GlobalTransform*local.GetEndpoint(i);minimum=minimum.Min(point);maximum=maximum.Max(point);}
        state.Label.GlobalPosition=new Vector3((minimum.X+maximum.X)*.5f,maximum.Y+.12f,(minimum.Z+maximum.Z)*.5f);
    }
    void RefreshAllObjectLabels()
    {
        if (_restoringEntries) return;
        var ids = _entries.Select(e => e.Data.Id).ToHashSet(StringComparer.Ordinal);
        foreach(string id in _objectAppearanceStates.Keys.Where(id=>!ids.Contains(id)).ToArray()){ReleaseObjectAppearanceState(_objectAppearanceStates[id]);_objectAppearanceStates.Remove(id);}
        foreach(var entry in _entries)
        {
            if (!_objectAppearanceStates.TryGetValue(entry.Data.Id, out var state))
            {
                if (!_sceneSettings.ObjectLabelsVisible || !entry.Data.Appearance.ShowLabel) continue;
                state = EnsureObjectAppearanceState(entry);
            }
            RefreshObjectLabel(entry,state);
        }
        foreach(var camera in _cameras)foreach(var label in camera.Rig.GetChildren().OfType<Label3D>()){label.Text=camera.Name;label.Visible=_sceneSettings.ObjectLabelsVisible&&camera.ShowLabel;}
    }

    void BuildObjectAppearanceInspector()
    {
        _objectAppearancePanel=new VBoxContainer();_objectAppearancePanel.AddThemeConstantOverride("separation",5);_inspector.AddChild(_objectAppearancePanel);
        _objectShowLabel=new CheckButton{Text="Show label"};_objectShowLabel.Toggled+=shown=>
        {
            if(_refreshing)return;PushUndo();
            if(_selectedCamera is {} camera)camera.ShowLabel=shown;
            else if(_selected!=null)
            {
                foreach(var entry in SelectedEntries()){entry.Data.Appearance??=new();entry.Data.Appearance.ShowLabel=shown;}
            }
            RefreshAllObjectLabels();
        };_objectAppearancePanel.AddChild(_objectShowLabel);
        _objectMaterialHeader=Button("▾ Material",()=>{},true);_objectMaterialHeader.Alignment=HorizontalAlignment.Left;_objectMaterialHeader.ClipText=true;_objectMaterialHeader.AddThemeFontSizeOverride("font_size",11);_objectMaterialHeader.AddThemeStyleboxOverride("normal",CompactStyle(new Color("24232b"),6,4));_objectMaterialHeader.ButtonPressed=true;_objectAppearancePanel.AddChild(_objectMaterialHeader);
        _objectMaterialControls=new VBoxContainer();_objectMaterialControls.AddThemeConstantOverride("separation",4);_objectAppearancePanel.AddChild(_objectMaterialControls);
        _objectOpacity=Spin(0,100,.1,100);_objectOpacity.SizeFlagsHorizontal=SizeFlags.ExpandFill;
        _objectOpacity.ValueChanged+=value=>
        {
            if(_refreshing||_selected==null)return;
            var targets=SelectedEntries().Where(e=>!IsEditorHelperKind(e.Data.Kind)).ToList();
            if(targets.Count<=1){var b=AnimationBindings(_selected.Data.Id).FirstOrDefault(x=>x.Path=="Opacity");b?.Write?.Invoke(value/100);return;}
            PushUndo();
            double norm=Math.Clamp(value/100,0,1);
            foreach(var entry in targets)
            {
                var binding=AnimationBindings(entry.Data.Id).FirstOrDefault(x=>x.Path=="Opacity");
                if(binding==null)continue;
                if(WriteState(entry.Data.Id,"Opacity",norm)){}
                else if(_autoKey||binding.Curve()?.Keys.Count>0)PropertyCurveRuntime.Upsert(binding.EnsureCurve(),_time,norm);
                else entry.Data.Appearance.Opacity=(float)norm;
            }
            SetTime(_time);RefreshAnimatedProperties();
        };
        _objectMaterialControls.AddChild(Row(Text("Opacity",11,true),_objectOpacity,Text("%",11,true),AnimatedParameterKey("Opacity")));
        _objectMaterialHeader.Pressed+=()=>{_objectMaterialExpanded=!_objectMaterialExpanded;_objectMaterialControls.Visible=_objectMaterialExpanded;UpdateMaterialHeaderLabel();};
        _objectColor=new ColorPickerButton{EditAlpha=false,CustomMinimumSize=new Vector2(42,27)};_objectColorHex=new LineEdit{PlaceholderText="#RRGGBB",SizeFlagsHorizontal=SizeFlags.ExpandFill};_objectColorHex.TextSubmitted+=hex=>
        {
            if(_refreshing||_selected==null)return;string value=hex.Trim();if(!Color.HtmlIsValid(value)){Error("Enter a valid RGB color, for example #b8bcc8.");return;}SetSelectedObjectColor(Color.FromHtml(value));
        };
        _objectColor.Pressed+=()=>{if(_selected==null)return;_objectColorGesture=true;BeginNumericGesture();};_objectColor.PopupClosed+=()=>{if(_objectColorGesture){_objectColorGesture=false;EndNumericGesture();}};
        _objectColor.ColorChanged+=color=>{if(!_refreshing&&_selected!=null)SetSelectedObjectColor(color);};_objectMaterialControls.AddChild(Row(Text("Color",11,true),_objectColor,_objectColorHex));
        var palette=new HBoxContainer();palette.AddThemeConstantOverride("separation",3);
        foreach(string hex in new[]{"e34b91","ed5656","ef9b4d","e6cd46","57bd70","41bba5","4fafe1","9475d9","aab0bc"})
        {
            var color=new Color(hex);var swatch=Button("",()=>SetSelectedObjectColor(color));swatch.TooltipText="#"+hex;swatch.CustomMinimumSize=new Vector2(22,22);var normal=Style(color,11);normal.SetContentMarginAll(0);swatch.AddThemeStyleboxOverride("normal",normal);var hover=Style(color.Lightened(.18f),11);hover.SetContentMarginAll(0);swatch.AddThemeStyleboxOverride("hover",hover);swatch.AddThemeStyleboxOverride("pressed",normal);palette.AddChild(swatch);
        }
        _objectMaterialControls.AddChild(palette);_objectOriginalColor=Button("Original materials",()=>SetSelectedObjectColor(null));_objectMaterialControls.AddChild(_objectOriginalColor);
        UpdateObjectAppearanceInspector();
    }
    void SetSelectedObjectColor(Color? color)
    {
        if(_selected==null)return;
        if(color is {} candidate&&(!float.IsFinite(candidate.R)||!float.IsFinite(candidate.G)||!float.IsFinite(candidate.B)))throw new FormatException("Object color must contain finite RGB values.");
        var targets=SelectedEntries().Where(e=>!IsEditorHelperKind(e.Data.Kind)).ToList();
        if(targets.Count==0)return;
        PushUndo();
        foreach(var entry in targets)
        {
            if(WriteStateColor(entry,color))continue;
            entry.Data.Appearance??=new();
            entry.Data.Appearance.ColorOverride=color is {} chosen?new[]{Math.Clamp(chosen.R,0,1),Math.Clamp(chosen.G,0,1),Math.Clamp(chosen.B,0,1)}:null;
            ApplyObjectAppearance(entry);
        }
        if(_stateChanges.Count>0)SetTime(_time);
        UpdateObjectAppearanceInspector();
    }
    void UpdateObjectAppearanceInspector()
    {
        if(_objectAppearancePanel==null)return;bool old=_refreshing;_refreshing=true;bool item=_selected!=null,camera=_selectedCamera!=null;
        _objectAppearancePanel.Visible=_inspectorSection=="Object"&&(item||camera);_objectShowLabel.Disabled=!item&&!camera;_objectShowLabel.ButtonPressed=_selectedCamera?.ShowLabel??_selected?.Data.Appearance?.ShowLabel??true;
        _objectShowLabel.TooltipText=_sceneSettings.ObjectLabelsVisible?"Show this name in the working viewport. Labels are excluded from rendered exports.":"Global object labels are hidden in 3D scene settings.";
        var targets=item?SelectedEntries():new List<Entry>();
        var materialTargets=targets.Where(e=>!IsEditorHelperKind(e.Data.Kind)).ToList();
        bool materialObject=materialTargets.Count>0;_objectMaterialHeader.Visible=materialObject;_objectMaterialControls.Visible=materialObject&&_objectMaterialExpanded;
        if(materialObject)
        {
            var lead=materialTargets.FirstOrDefault(e=>e==_selected)??materialTargets[0];
            if(_objectOpacity!=null)
            {
                double opacity=Math.Clamp(StateValue(lead.Data.Id,"Opacity")??PropertyCurveRuntime.Evaluate(lead.Data.PropertyAnimation.Channels.GetValueOrDefault("Opacity"),_time,lead.Data.Appearance?.Opacity??1),0,1);
                _objectOpacity.Value=opacity*100;
            }
            var color=AppearanceColor(lead.Data.Appearance??new());if(color==null){var mesh=Descendants(lead.Node).OfType<MeshInstance3D>().FirstOrDefault(m=>m.Mesh!=null);color=mesh?.GetActiveMaterial(0) is BaseMaterial3D material?material.AlbedoColor:new Color("b8bcc8");}
            _objectColor.Color=color.Value;_objectColorHex.Text="#"+color.Value.ToHtml(false);_objectOriginalColor.Disabled=materialTargets.All(e=>e.Data.Appearance?.ColorOverride==null);
            UpdateMaterialHeaderLabel();
        }
        _refreshing=old;
    }
    void UpdateMaterialHeaderLabel()
    {
        if(_objectMaterialHeader==null)return;
        string pct=_objectOpacity!=null?$"{_objectOpacity.Value:0}%":"100%";
        string hex=_selected?.Data.Appearance?.ColorOverride!=null&&_objectColorHex!=null?" · "+_objectColorHex.Text:"";
        _objectMaterialHeader.Text=(_objectMaterialExpanded?"▾ ":"▸ ")+"Material · "+pct+hex;
        _objectMaterialHeader.ButtonPressed=_objectMaterialExpanded;
    }
}
