using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GoPrevis;

public partial class GoPrevisApp
{
    AnimatedExportGeometry BuildAnimatedExportGeometry(float aspect) => new(this, aspect);

    /// <summary>Clean glTF scene and bindings to the evaluated editor shot. The staging
    /// tree shares immutable mesh/texture resources and never reparents live nodes.</summary>
    sealed class AnimatedExportGeometry : IDisposable
    {
        readonly GoPrevisApp _app;
        readonly float _aspect;
        readonly Node3D _scene = new() { Name = "GoPrevisShot" };
        readonly List<ExportNode> _nodes = new();
        readonly List<(string Id, string Name, ExportNode Node)> _objects = new();
        readonly Dictionary<Skeleton3D, ExportRig> _rigs = new();
        readonly List<(MeshInstance3D Copy, MeshInstance3D Source)> _pendingSkins = new();
        ExportNode? _active;

        sealed class ExportNode(string token, string label)
        {
            public readonly string Token = token, Label = label;
            public int Index = -1;
            public Func<Transform3D>? Transform;
            public Func<bool>? Visible;
            public Action<AnimatedGltfWriter,int>? Properties;
        }

        sealed record ExportRig(Skeleton3D Source, Skeleton3D Copy, string[] BoneTokens)
        {
            public Skin? RigidSkin;
        }

        internal AnimatedExportGeometry(GoPrevisApp app, float aspect)
        {
            _app=app;
            _aspect=aspect;
            try
            {
                foreach (var entry in app._entries) AddEntry(entry);
                foreach (var (copy, source) in _pendingSkins) AttachNativeSkin(copy, source);
                if (app._sceneGround is {} ground)
                    AddMesh(ground,_scene,"Ground",true,true);
                foreach (var camera in app._cameras) AddCamera(camera);
                if (app._lighting.DirectionalEnabled || app._sceneAnimation.Channels.ContainsKey("Scene.StudioKeyEnabled"))
                    AddStudioLight();
            }
            catch { _scene.Free(); throw; }
        }

        ExportNode Allocate(string label)
        {
            var descriptor=new ExportNode("gp"+_nodes.Count.ToString("D7",System.Globalization.CultureInfo.InvariantCulture),label);
            _nodes.Add(descriptor);
            return descriptor;
        }

        void Attach(Node parent, Node3D child, string name, Transform3D transform)
        {
            child.Name=name;
            parent.AddChild(child);
            child.Owner=_scene;
            child.Transform=transform;
        }

        void AddEntry(Entry entry)
        {
            var root=new Node3D();
            var obj=Allocate(entry.Data.Name);
            Attach(_scene,root,obj.Token,entry.Node.GlobalTransform);
            obj.Transform=()=>entry.Node.GlobalTransform;
            obj.Visible=()=>entry.Node.IsVisibleInTree();
            _objects.Add((entry.Data.Id,entry.Data.Name,obj));
            var extras=new Godot.Collections.Dictionary { ["goPrevisId"]=entry.Data.Id, ["goPrevisKind"]=entry.Data.Kind };
            if(entry.Data.Parent is {} parent)
            { extras["goPrevisParentId"]=parent.TargetId; extras["goPrevisParentBone"]=parent.BoneName; }
            root.SetMeta("extras",extras);

            // Collect renderable branches including currently hidden meshes: their
            // visibility may change later in the shot. Exclude editor-only meshes.
            var needed=new HashSet<Node>();
            foreach(var child in Descendants(entry.Node))
            {
                bool include=child is Skeleton3D or Light3D ||
                    child is MeshInstance3D { Mesh: not null } mesh && (mesh.Layers&1u)!=0 && mesh.Mesh.GetSurfaceCount()>0;
                if(!include) continue;
                for(Node? n=child;n!=null&&n!=entry.Node;n=n.GetParent()) needed.Add(n);
            }
            bool character=entry.Node is RiggedActor;
            bool internalMotion=entry.Player!=null;
            bool animateMaterial=internalMotion || entry.Data.PropertyAnimation.Channels.Any(pair=>
                (pair.Key=="Opacity"||pair.Key.StartsWith("Color.",StringComparison.Ordinal)) && pair.Value.Keys.Count>0);
            foreach(Node child in entry.Node.GetChildren())
                AddBranch(child,root,needed,character,internalMotion,animateMaterial);
        }

        void AddBranch(Node original,Node3D parent,HashSet<Node> needed,bool human,bool internalMotion,bool animateMaterial)
        {
            if(!needed.Contains(original))return;
            Node3D destination=parent;
            if(original is Skeleton3D skeleton)
                destination=AddRig(skeleton,parent);
            else if(original is BoneAttachment3D attachment)
            {
                var originalSkeleton=attachment.UseExternalSkeleton?
                    attachment.GetNodeOrNull<Skeleton3D>(attachment.ExternalSkeleton):attachment.GetParent() as Skeleton3D;
                if(originalSkeleton==null||!_rigs.TryGetValue(originalSkeleton,out var rig))
                    throw new InvalidDataException("Unresolved bone attachment in export: "+attachment.Name);
                int bone=attachment.BoneIdx>=0?attachment.BoneIdx:originalSkeleton.FindBone(attachment.BoneName);
                if(bone<0||bone>=rig.BoneTokens.Length)throw new InvalidDataException("Unknown attachment bone: "+attachment.BoneName);
                if(human)
                {
                    foreach(var child in Descendants(attachment).OfType<MeshInstance3D>().Where(m=>m.Mesh!=null&&(m.Layers&1u)!=0))
                        AddRigidBodyPart(rig,bone,attachment,child,animateMaterial);
                    return;
                }
                var copy=new BoneAttachment3D { BoneName=rig.BoneTokens[bone], BoneIdx=bone };
                Attach(rig.Copy,copy,"Attachment"+_nodes.Count,Transform3D.Identity);
                destination=copy;
            }
            else if(original is MeshInstance3D mesh && mesh.Mesh!=null && (mesh.Layers&1u)!=0)
            {
                destination=AddMesh(mesh,parent,mesh.Name,internalMotion,animateMaterial);
                if(mesh.GetNodeOrNull<Skeleton3D>(mesh.Skeleton)!=null && HasVertexWeights(mesh.Mesh))
                    _pendingSkins.Add(((MeshInstance3D)destination,mesh));
            }
            else if(original is Light3D light)
                destination=AddLight(light,parent);
            else if(original is Node3D spatial)
            {
                destination=new Node3D();var node=Allocate(original.Name);
                Attach(parent,destination,node.Token,spatial.Transform);
                if(internalMotion)node.Transform=()=>spatial.Transform;
            }
            foreach(Node child in original.GetChildren())
                AddBranch(child,destination,needed,human,internalMotion,animateMaterial);
        }

        Skeleton3D AddRig(Skeleton3D source,Node3D parent)
        {
            // Godot exports skeleton joints instead of a Skeleton3D node. A carrier
            // retains that node's transform (including imported armature unit scales).
            var carrier=new Node3D();var root=Allocate(source.Name);
            Attach(parent,carrier,root.Token,source.Transform);root.Transform=()=>source.Transform;
            var copy=new Skeleton3D();
            Attach(carrier,copy,"Skeleton",Transform3D.Identity);
            var tokens=new string[source.GetBoneCount()];
            for(int i=0;i<tokens.Length;i++)
            {
                int bone=i;var joint=Allocate(source.GetBoneName(bone));
                tokens[bone]=joint.Token;
                copy.AddBone(joint.Token);
                copy.SetBoneRest(bone,source.GetBoneRest(bone));
                copy.SetBonePose(bone,source.GetBonePose(bone));
                joint.Transform=()=>source.GetBonePose(bone);
            }
            for(int i=0;i<tokens.Length;i++) copy.SetBoneParent(i,source.GetBoneParent(i));
            _rigs.Add(source,new ExportRig(source,copy,tokens));
            return copy;
        }

        static bool HasVertexWeights(Mesh mesh)
        {
            for(int i=0;i<mesh.GetSurfaceCount();i++)
                if(mesh.SurfaceGetArrays(i)[(int)Mesh.ArrayType.Bones].VariantType!=Variant.Type.Nil) return true;
            return false;
        }

        void AttachNativeSkin(MeshInstance3D copy,MeshInstance3D source)
        {
            var skeleton=source.GetNodeOrNull<Skeleton3D>(source.Skeleton);
            if(skeleton==null||!_rigs.TryGetValue(skeleton,out var rig))
                throw new InvalidDataException("Missing skeleton for "+source.Name);
            var original=source.Skin;
            if(original==null)copy.Skin=RestSkin(rig);
            else
            {
                var skin=new Skin();
                skin.SetBindCount(original.GetBindCount());
                for(int i=0;i<skin.GetBindCount();i++)
                {
                    string name=original.GetBindName(i);
                    int bone=name.Length>0?skeleton.FindBone(name):original.GetBindBone(i);
                    if(bone<0||bone>=rig.BoneTokens.Length)
                        throw new InvalidDataException($"Invalid skin binding on {source.Name} at index {i}.");
                    skin.SetBindBone(i,bone);skin.SetBindName(i,rig.BoneTokens[bone]);skin.SetBindPose(i,original.GetBindPose(i));
                }
                copy.Skin=skin;
            }
            copy.Skeleton=copy.GetPathTo(rig.Copy);
        }

        static Skin RestSkin(ExportRig rig)
        {
            if(rig.RigidSkin!=null)return rig.RigidSkin;
            var skin=new Skin();
            skin.SetBindCount(rig.BoneTokens.Length);
            for(int i=0;i<rig.BoneTokens.Length;i++)
            {
                skin.SetBindBone(i,i);skin.SetBindName(i,rig.BoneTokens[i]);
                skin.SetBindPose(i,rig.Source.GetBoneGlobalRest(i).AffineInverse());
            }
            return rig.RigidSkin=skin;
        }

        void AddRigidBodyPart(ExportRig rig,int bone,BoneAttachment3D attachment,MeshInstance3D source,bool animatedMaterial)
        {
            Transform3D offset=Transform3D.Identity;
            for(Node current=source;current!=attachment;current=current.GetParent())
                if(current is Node3D spatial)offset=spatial.Transform*offset;
            var rest=rig.Source.GetBoneGlobalRest(bone)*offset;
            var converted=new ArrayMesh();
            for(int surface=0;surface<source.Mesh.GetSurfaceCount();surface++)
            {
                var arrays=source.Mesh.SurfaceGetArrays(surface);
                var vertices=arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var normals=arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
                var normalMatrix=rest.Basis.Inverse().Transposed();
                for(int i=0;i<vertices.Length;i++)vertices[i]=rest*vertices[i];
                for(int i=0;i<normals.Length;i++)normals[i]=(normalMatrix*normals[i]).Normalized();
                arrays[(int)Mesh.ArrayType.Vertex]=vertices;
                if(normals.Length>0)arrays[(int)Mesh.ArrayType.Normal]=normals;
                if(arrays[(int)Mesh.ArrayType.Tangent].VariantType!=Variant.Type.Nil)
                {
                    var tangents=arrays[(int)Mesh.ArrayType.Tangent].AsFloat32Array();
                    for(int t=0;t<tangents.Length;t+=4)
                    {
                        var dir=(rest.Basis*new Vector3(tangents[t],tangents[t+1],tangents[t+2])).Normalized();
                        tangents[t]=dir.X;tangents[t+1]=dir.Y;tangents[t+2]=dir.Z;
                        if(rest.Basis.Determinant()<0)tangents[t+3]*=-1;
                    }
                    arrays[(int)Mesh.ArrayType.Tangent]=tangents;
                }
                var bones=new int[vertices.Length*4];var weights=new float[bones.Length];
                for(int i=0;i<vertices.Length;i++){bones[i*4]=bone;weights[i*4]=1;}
                arrays[(int)Mesh.ArrayType.Bones]=bones;arrays[(int)Mesh.ArrayType.Weights]=weights;
                converted.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles,arrays);
            }
            string partLabel=rig.Source.GetBoneName(bone)+" "+source.Mesh.GetClass();
            var copy=AddMesh(source,rig.Copy,partLabel,false,animatedMaterial,converted,Transform3D.Identity);
            copy.Skin=RestSkin(rig);copy.Skeleton=copy.GetPathTo(rig.Copy);
        }

        MeshInstance3D AddMesh(MeshInstance3D source,Node3D parent,string label,bool moving,bool animatedMaterial,
            Mesh? geometry=null,Transform3D? initial=null)
        {
            var node=Allocate(label);
            var mesh=new MeshInstance3D { Mesh=geometry??source.Mesh,Skeleton=new NodePath("") };
            Attach(parent,mesh,node.Token,initial??source.Transform);
            if(moving)node.Transform=()=>source.Transform;
            node.Visible=source.IsVisibleInTree;
            int surfaces=mesh.Mesh.GetSurfaceCount();
            for(int i=0;i<surfaces;i++)
            {
                Material? material=source.GetActiveMaterial(i);
                if(animatedMaterial)
                {
                    material=material?.Duplicate(false) as Material ?? new StandardMaterial3D();
                }
                mesh.SetSurfaceOverrideMaterial(i,material);
            }
            int shapes=source.GetBlendShapeCount();
            var weights=new float[shapes];
            if(shapes>0||animatedMaterial)node.Properties=(writer,index)=>
            {
                for(int i=0;i<shapes;i++)weights[i]=source.GetBlendShapeValue(i);
                if(shapes>0)writer.SetWeights(index,weights);
                if(animatedMaterial)for(int i=0;i<surfaces;i++)
                {
                    var material=source.GetActiveMaterial(i) as BaseMaterial3D;
                    writer.SetMaterialColor(index,i,(material?.AlbedoColor??Colors.White).SrgbToLinear());
                }
            };
            return mesh;
        }

        Node3D AddLight(Light3D source,Node3D parent)
        {
            Light3D copy=source switch {
                OmniLight3D omni=>new OmniLight3D{OmniRange=omni.OmniRange},
                SpotLight3D spot=>new SpotLight3D{SpotRange=spot.SpotRange,SpotAngle=spot.SpotAngle,SpotAngleAttenuation=spot.SpotAngleAttenuation},
                _=>new DirectionalLight3D()
            };
            copy.LightEnergy=1;copy.LightColor=source.LightColor;
            var node=Allocate(source.Name);Attach(parent,copy,node.Token,source.Transform);
            node.Transform=()=>source.Transform;node.Visible=source.IsVisibleInTree;
            node.Properties=(writer,index)=>SampleLight(writer,index,source);
            return copy;
        }
        static void SampleLight(AnimatedGltfWriter writer,int index,Light3D source)
        {
            float range=source switch { OmniLight3D omni=>omni.OmniRange, SpotLight3D spot=>spot.SpotRange,_=>0 };
            float energy=source.IsVisibleInTree()?source.LightEnergy:0;
            writer.SetLight(index,source.LightColor.SrgbToLinear(),writer.ReadLightIntensity(index)*energy,range);
        }

        void AddStudioLight()
        {
            var initial=_app._lighting.GetNodeOrNull<DirectionalLight3D>("Directional_light");
            var copy=new DirectionalLight3D { LightEnergy=1,LightColor=Colors.White };
            var node=Allocate("Studio directional light");
            var pose=initial?.GlobalTransform??new Transform3D(Basis.FromEuler(new Vector3(-48,-28,0)*Mathf.Pi/180),Vector3.Zero);
            Attach(_scene,copy,node.Token,pose);
            node.Properties=(writer,index)=>
            {
                var live=_app._lighting.GetNodeOrNull<DirectionalLight3D>("Directional_light");
                if(live!=null)SampleLight(writer,index,live);
                else writer.SetLight(index,Colors.White,0,0);
            };
        }
        void AddCamera(CameraEntry source)
        {
            float YFov()=>2*Mathf.Atan(Mathf.Tan(Mathf.DegToRad(source.Rig.ShotCamera.Fov)*.5f)/_aspect);
            var node=Allocate(source.Name);
            var shot=source.Rig.ShotCamera;
            var camera=new Camera3D { KeepAspect=Camera3D.KeepAspectEnum.Height,Fov=Mathf.RadToDeg(YFov()),Near=shot.Near,Far=shot.Far };
            Attach(_scene,camera,node.Token,shot.GlobalTransform);
            node.Transform=()=>shot.GlobalTransform;
            node.Properties=(writer,index)=>{writer.SetLens(index,YFov());writer.SetOptics(index,source.Rig.SensorWidthMm,source.Rig.DepthOfField,source.Rig.Aperture,source.Rig.FocusDistance,source.Rig.Shift);};
            _objects.Add((source.Id,source.Name,node));
            if(source.Id==_app.ActiveCameraId)_active=node;
        }
        public void BuildBaseGlb(string path)=>WriteGlb(_scene,path);
        public void Bind(AnimatedGltfWriter writer)
        {
            foreach(var node in _nodes)
            {
                node.Index=writer.FindNode(node.Token);
                writer.SetNodeDisplayName(node.Index,node.Label);
            }
            foreach(var obj in _objects)writer.RegisterObject(obj.Id,obj.Name,obj.Node.Index);
            if(_active!=null)writer.SetActiveCamera(_active.Index);
        }
        public void Sample(AnimatedGltfWriter writer)
        {
            foreach(var node in _nodes)
            {
                if(node.Transform!=null)writer.SetTransform(node.Index,node.Transform());
                if(node.Visible!=null)writer.SetVisibility(node.Index,node.Visible());
                node.Properties?.Invoke(writer,node.Index);
            }
            Color background=_app._sceneDisplayEnvironment?.Environment?.BackgroundColor??Colors.Black;
            writer.SetEnvironment(background.SrgbToLinear(),_app._lighting.Brightness);
        }
        public void Dispose()=>_scene.Free();
    }
}
