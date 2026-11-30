"""Validate the evaluated, visible meshes and lens in the rig fixture's saved .blend."""
import json
from pathlib import Path
import sys

import bpy
from mathutils import kdtree, Vector


def check(filename):
    truth=json.loads(Path(filename).read_text(encoding="utf-8-sig"))
    scene=bpy.context.scene
    meshes=[o for o in scene.objects if o.type=='MESH' and any(m.type=='ARMATURE' for m in o.modifiers)]
    assert len(meshes)>=2 and len([o for o in scene.objects if o.type=='ARMATURE'])>=2
    errors=[]
    for sample in truth['samples']:
        scene.frame_set(sample['frame']+1)
        graph=bpy.context.evaluated_depsgraph_get()
        verts=[]
        for obj in meshes:
            live=obj.evaluated_get(graph)
            mesh=live.to_mesh()
            try: verts.extend(live.matrix_world @ v.co for v in mesh.vertices)
            finally: live.to_mesh_clear()
        tree=kdtree.KDTree(len(verts))
        for i,p in enumerate(verts):tree.insert(p,i)
        tree.balance()
        row={'frame':sample['frame']+1}
        for name in ('face','fox'):
            distances=[tree.find(Vector((x,-z,y)))[2] for x,y,z in sample[name]]
            row[name]=max(distances)
        row['lens']=abs(scene.camera.evaluated_get(graph).data.lens-sample['lens'])
        errors.append(row)
    print('BLENDER_RIG_MEASUREMENTS',json.dumps(errors),flush=True)
    assert all(r['face']<.004 and r['fox']<.004 and r['lens']<.002 for r in errors),errors
    print('BLENDER_RIG_VERIFIED',len(meshes),'deformed meshes')


if __name__=='__main__':
    check(sys.argv[sys.argv.index('--')+1])
