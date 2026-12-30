using System.Text.Json;

namespace GoPrevis;

public static class AiProgramGuide
{
    public static string Json()=>JsonSerializer.Serialize(new{
        rules=new[]{
            "For changes behind a shot camera, read get_scene, then use inspect_view(mode=reverse_camera,cameraId=...) and inspect_view(mode=top). On a roofed room set cutHeight in the top view to see below the ceiling. Focus an object or one of its mesh paths and inspect an oblique view to judge depth, trim and clearances.",
            "inspect_object returns actual scene mesh paths, world bounds and surface materials. To extend existing architecture, use an unused object id, sourceObjectId, optional sourcePart and empty assetId. This creates an independent static geometry copy at its evaluated transform. Give it its own path or property keys as needed.",
            "Create unique flat-sided pieces with AiObject.profile. Supply an ordered non-intersecting XY outline in local metres and a positive extrusion depth along +Z. To match a finish exactly, fill materialObjectId, materialPart and materialSurface from inspect_object. For an opening, assemble separate side and lintel pieces. Each piece can have a color and an animated transform.",
            "For a vaulted ceiling, roof or other nonplanar form give a new object geometry.vertices as local XYZ points and geometry.triangles as consecutive triples of zero-based indices. Use counterclockwise front faces, measured local dimensions, optional per-vertex UV pairs, and a surface material from the reference object. Check the draft from multiple viewpoints before assembling repeated pieces.",
            "After stage_scene_changes, use inspect_view(source=draft) to inspect off-camera work from the same reverse, top or custom view. A draft view is temporary. Rehearse and visually assess the complete shot with inspect_staged_scene before committing.",
            "Compound objects are groups: create one object with assetId=group and give its parts parentId with the id of the group. Positions of the parts are inside the group. Animate, turn or copy the group as a whole; copyObjectId copies everything in it.",
            "A dome comes from shape with values (radius, height, ribs, ribDepth, thickness, sides, rings, smooth), not from the library or from geometry. Its values stay editable. Put what sits on its top there with follows on axis Y, so it stays on when the height changes.",
            "A prop that changes hands uses handOvers: Attach at the time a hand reaches it, with the bone from get_asset_details, and Release or until when it is put down. Bring the hand there with reaches of the person at the same time, not with poseKeys. Never imitate holding with position keys.",
            "Character/car travel is an ActorPathData curve in world metres, with orientToPath=true. Mocap animates the body, not its route.",
            "For normal forward walking/running, use travelFacing=Forward, base rotation Y=0, no yaw correction keys, path enabled and in-place mocap. The runtime adds path tangent orientation after mocap blending.",
            "Use travelFacing=Backward/Left/Right only for an explicit artistic request, with the matching yaw correction. Manual and InPlace are explicit exceptions; do not use them to bypass a forward-walk request.",
            "For continuous constant-speed travel choose pathTiming=Constant speed. The program assigns arrival times by curve arc length. Authored timing is for pauses/acceleration; never ease to a full stop at every intermediate waypoint.",
            "Object position/rotation keys are additive corrections above the path. Scale keys are factors. They are not the normal route for walking characters or driving cars.",
            "For any orbit/circle/oblet, camera.intent=Orbit and camera.movement.mode=Orbit. Supply targetId, radius, startAngleDegrees, orbitDegrees, heights, start, duration and easing. Use Linear for constant angular velocity. Never approximate a circle with position/rotation keys.",
            "Orbit is evaluated analytically at every time, with a live aim toward its target. 360 degrees returns exactly to the starting composition. No transform keys are required.",
            "For dolly/truck/crane, camera.movement.mode=Path and intent=Dolly/Crane/Path; supply a smooth timed path and aimAtTarget. A two-point path is a linear dolly; more points define a continuous curve. Constant speed is preferred.",
            "For camera follow, disable procedural movement, enable Follow and Look at with the same target and suitable offsets. Follow and movement cannot both own position.",
            "Camera flight uses its own position path. movement.aimPath is a separate world-space target curve with its own times; this supports an initial stationary pan, rising street crossing and a final front-facing close-up. Use Smooth authored timing for continuous speed across timed camera waypoints, and independent Lens keys for focal length.",
            "Dogs on leads can use cylinder objects with Link endpoints: StartTargetId/person, StartBone/RightHand; EndTargetId/dog, EndBone from actual asset details (e.g. Head). Offsets are in endpoint bone space. The line follows both animated endpoints at every time.",
            "Large scenes should be staged in complete item batches with stage_scene_changes. Read get_staged_scene and inspect_staged_scene for the complete saved draft. Paid provider replies, tool progress, reviewed plans and usage are checkpointed; continue the same task rather than starting over.",
            "User floor-plan/elevation/reference images accompany the written brief. A Top view sketch uses X horizontally and -Z upwards; a Side view uses X horizontally and Y upwards. Respect explicit user notes for orientation/scale.",
            "Static cameras need a position and lookAtPoint or Look at binding. Avoid redundant rotation keys under live aiming. Inspect unfamiliar assets for real bounds and rig information.",
            "Camera path points are absolute world XYZ with absolute shot arrival times. Orbit center is the target's sampled world position plus targetOffset; heights are above this aim point. Positive angle rotates +Z toward +X.",
            "Walking clips should end or blend to Idle when travel stops. With blendIn>0 clips must overlap. Inspect the resulting plan before committing it.",
            "Workflow: read scene/guide and search assets, inspect_scene_plan with a complete proposal, fix reported errors, inspect the actual camera/gait images, assess_preview with concrete observations, then apply_scene_plan with the accepted planId. Invalid, unreviewed or visually unassessed proposals cannot be committed."
        },examples=new{
            forwardWalk=new{pathTiming="Constant speed",orientToPath=true,travelFacing="Forward",rotation=new[]{0,0,0},inPlace=true,positionKeys=0},
            fullOrbit=new{intent="Orbit",mode="Orbit",radius=7,orbitDegrees=360,startAngleDegrees=180,startHeight=1.5,endHeight=1.5,easing="Linear",positionKeys=0,rotationKeys=0},
            domeWithFinial=new{objects=new object[]{new{id="roof",assetId="group"},new{id="dome",parentId="roof",shape=new{type="dome",values=new[]{new{name="radius",value=3.0},new{name="height",value=2.2}}}},new{id="finial",assetId="cylinder",parentId="roof",follows=new[]{new{axis="Y",sourceId="dome",point="top",offset=0.0,overwrite=false}}}}},
            pickUpDrinkPutDown=new{objects=new object[]{new{id="person",reaches=new object[]{new{hand="RightHand",time=2.0,targetId="cup"},new{hand="RightHand",time=3.5,targetId="person",bone="Head",until=4.0},new{hand="RightHand",time=5.0,targetId="table",back=6.0}}},new{id="cup",handOvers=new object[]{new{action="Attach",time=2.0,targetId="person",bone="RightHand"},new{action="Release",time=5.0}}}}},
            dolly=new{intent="Dolly",mode="Path",pathTiming="Constant speed",aimAtTarget=true,positionKeys=0}
        }},AiDirectorClient.Json);
}
