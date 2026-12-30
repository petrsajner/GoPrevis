# Animation editor - GoPrevis 0.22.0

This version adds timeline navigation and reusable editable actions to the shared property-animation system, independent axes, and value/speed graphs. The UI is English. Projects still use schema 14 and existing animation remains compatible. Use GoPrevis 0.22.0 or newer for the navigation, user-action and object-opacity features described here.

## First animation

1. Select an object and move the playhead to the starting frame.
2. Click the diamond next to Position X to key that axis, or the Position group diamond to key XYZ together. **Key transform / K** captures the transform groups.
3. Move to another time and change X. An already animated property writes a new key at the playhead. **Auto key** also starts keys for newly edited scene properties.
4. Open **Dope sheet** below the viewport. Expand the object, **Transform**, then **Position**. X, Y and Z have independent keys and times.
5. Select a property and switch to **Graph**. Choose **Value graph** or **Speed graph**.

On a path-driven object, the transform channels remain the manual correction layer above the path. Pose corrections remain above the blended source motion. Camera Follow / Look at and native movement expose animatable offsets and parameters; their Position/Rotation key buttons key the live controller offsets.

## One animation workspace

- **Dope sheet** shows the parameter hierarchy and its key diamonds.
- **Graph** shares that hierarchy and displays the selected property curves.
- **Clips** keeps source-motion sequencing, IN/OUT trimming, overlaps, paths and camera movement spans available, and also renders schema-14 property keys as compact green diamonds alongside legacy keys.
- **Work Area (In/Out)** sets an optional sub-range (`B` = In, `N` = Out, `Shift+B`/`Shift+N` or **In/Out** button to toggle, draggable amber `[` / `]` handles on the navigator) for seamless looped playback and partial-shot exports.
- **Animated only** shows keyed properties; **Selected only** follows the selected scene object. A property's star pins it, and **Pinned** filters to those channels.
- Search narrows the property list. **Expand** offers all properties, animated properties, or collapse all. Individual object and group arrows work independently.
- Drag the horizontal divider to give the animation workspace more room. Its toolbar adapts to the window width.

Click a property row to select it; Ctrl/Shift extends selection. A group row can select its descendants. Double-click a dope-sheet row to add a key at that frame. Drag a rectangle from empty key space to select several keys, including keys on different properties and objects. Ctrl-click toggles keys; Shift-click adds them. Clicking an already selected key preserves the group, so dragging it moves every selected key together. An empty click clears the selection.

Group moves use one frame-snapped time offset. Relative timing stays intact, even across different layers. At the shot boundaries the entire group stops together, rather than individual keys bunching up at the edge. Occupied times on the same channel are protected: the editor adjusts the common offset to an available frame instead of deleting an unselected key. A drag creates one Undo operation only after the keys actually move. Delete removes selected animation. Undo/Redo restores the operation.

## Editing values in the hierarchy

In both **Dope sheet** and **Graph**, each individual property row has an editable numeric field beside its name. This is the property's current value at the playhead; it is separate from the selected-key fields in the graph toolbar.

1. Move the playhead to the frame you want to edit.
2. Click the numeric field, type the value and press **Enter** to apply it. Negative and fractional values are supported within that property's limits. Press **Escape** before committing to cancel the typed edit.
3. For fine adjustments, drag up or down on the field's arrow area. A small movement makes a small change; the complete scrub is one Undo operation.

Editing an already keyed property writes a key at the playhead. With **Auto key** enabled, editing an unkeyed property also starts its animation. With Auto key disabled, an unkeyed property's field changes its base value. Editing stops playback, and the field keeps your typed value while you work in it.

## Zooming and navigating time

The slim time navigator is an overview of the complete shot. Its highlighted window is the portion currently shown in the editor. Drag the middle of that window to move to an earlier or later section; drag either edge to change its range. Dope sheet, Graph and Clips share this time window, including when you change the selected object. Zooming is a view operation: it does not move keys, change the shot length or change the export range. Shots can be up to 600 seconds long.

1. Use **Fit shot** to see the full sequence. The time labels switch to minutes for long shots.
2. Point at the moment you want to inspect and roll the wheel over the tracks or graph. Zoom stays anchored under the pointer. Over the graph the wheel zooms time and values together and Alt+wheel only time.
3. Hold **Space** and drag to pan around the enlarged view. In Graph this moves both time and values. Middle-button dragging remains available. A tap of Space without dragging starts or pauses playback.
4. To adjust a small ease or settle, point at the value of interest in Graph and use **Ctrl+wheel** to zoom the vertical scale independently. Your value range stays in place while you edit keys or change time.
5. Select keys and press **F** with the mouse over the timeline to frame them, in Graph in time and value. Without selected keys F frames the shown curves. **Shift+F** shows the whole shot. **Fit values** fits the graph height to the current time window.

| Control in the animation workspace | Action |
| --- | --- |
| Wheel | Zoom time around the pointer, over Graph time and values. |
| Alt+wheel | Zoom only time. |
| Ctrl+wheel over Graph | Zoom values around the pointer. |
| Shift+wheel | Pan time. |
| Space+drag, or middle drag | Pan the view. |
| Alt+middle drag over Graph | Zoom time to the sides and values up and down. |
| Drag the numbers on the left of Graph | Stretch the values. |
| + / = and - | Zoom time in and out. |
| ; | Toggle a single-frame time window. |
| Shift+; | Toggle the full shot range. |
| Home / End | Go to the first / last shot frame. |
| F / Shift+F | Frame the selected keys, clip or curves / the whole shot. |
| B / N | Set Work Area In / Out at the playhead. |
| Shift+B / Shift+N | Toggle Work Area on or off. |

The hierarchy still scrolls vertically to reach more properties. Numeric text fields keep normal text-entry shortcuts; panning and property shortcuts do not intercept typing.

## Showing tracks with After Effects shortcuts

Click inside the animation workspace first. These shortcuts change the visible properties of the selected object or camera; they do not delete hidden animation. Press a property shortcut again to collapse its tracks. Hold **Shift** while pressing another property shortcut to add or remove that group from the current view.

| Shortcut | Revealed properties |
| --- | --- |
| P | Position XYZ. |
| R | Rotation XYZ. |
| S | Scale XYZ. |
| T | Opacity; intensity on a light; reference opacity on a camera. |
| U | Properties with keys. |
| UU | Keyed properties and authored values changed from their defaults. |
| SS | Selected properties and groups. |
| A | Camera point-of-interest and Look at offset controls. Prepared objects do not have a separate editable anchor-point track. |
| AA | Material color and opacity. |
| RR | Motion source offset and playback-rate controls. |
| Ctrl+` | Expand or collapse all properties of the selected target. |
| Ctrl+F | Find properties. |
| Alt+Shift+P / R / S / T | Add or remove the corresponding property keys at the playhead. |

Object **Opacity** is an animatable value from 0 to 1; the Material inspector displays it as a percentage. Fades preserve the source materials and textures. Removing an opacity animation restores the authored base opacity. Zero opacity also omits the object from depth and pose guidance; partially transparent objects retain their geometry in those guidance passes. Visibility remains a separate held on/off property.

Typing into search, or using **Expand**, clears a shortcut reveal mask so it does not conceal the properties you are trying to find. **Edit → Timeline shortcuts…** opens the in-app control guide.

These choices follow Adobe's [property-shortcut reference](https://helpx.adobe.com/after-effects/desktop/get-started/keyboard-shortcuts/keyboard-shortcuts-reference.html) and [Graph Editor navigation](https://helpx.adobe.com/after-effects/desktop/animate-in-after-effects/animation-basics/animation-basics.html). GoPrevis uses unmodified wheel movement for time zoom as requested; Adobe's Alt+wheel alternative is also supported.

## Saving your own editable animations

**My animations** in the **Motions** library contains your own editable actions. Bundled mocap motions remain source recordings. A saved action retains its keys, interpolation, separate axes and animation controls. It can include transforms, opacity and other keyed properties, a path, source-motion clips, additive pose corrections, and a camera's movement, aim path and lens animation.

### Save an action

1. Animate an object, prepared character or camera.
2. Select that target and choose **Edit → Save animation to library…**, or **Save animation…** at the bottom of Motions.
3. Give the action a name. It appears under **My animations**, with an object or camera icon and its duration. Search, Favorites and collections work as they do for other library items.

Saving records the complete target action, rather than only the visible or currently selected keys. It normalizes the action's time range for reuse. Human BVH sources are copied into the user library so the action does not depend on the original project's source folder.

### Reuse and edit an action

1. Select a compatible destination object or camera and move the playhead to the desired action start.
2. Double-click the saved action or use **Apply and edit animation**. You can also drag it onto a compatible scene target. Applying replaces that target's existing animation in one Undo operation; unrelated objects stay unchanged.
3. With **Relative placement** enabled, the action is placed at the destination. Use the right-click **Apply and edit (absolute)** command for the saved world coordinates. The action's duration is preserved; applying at a different project FPS uses the project's frame grid for its start, without changing its duration.
4. The Dope sheet opens with the target's animated properties expanded. Edit values, curves, keys, source clips or paths normally.
5. Click **Update saved** to replace that library entry with the edited action. **Save as…** creates another independent action instead. Existing scene copies are independent of library updates.

Right-click a My animations card for Apply/Edit, Update, Save as, Rename and Delete. Rename keeps the same library identity and Favorites. Delete removes the library entry; it does not remove already applied animation from a scene. Source files shared with scene copies are retained.

Generic object transform actions can be reused on other objects. Body corrections and native animal motions require compatible prepared skeletons; camera actions require a camera. Actions using Follow, Look at or linked-object references require their targets to be resolvable in the scene. An incompatible or missing-source apply explains the reason and leaves the document and history unchanged.

User actions are stored separately from the bundled catalog in `user://library/animations`. Saved project files contain their applied keys and controls, so playback does not require the original library card.

## Sequencing motion clips

Switch to **Clips**, then select a motion block on the character's motion track. Right-click it for **Duplicate**, **Copy**, **Paste** and **Delete**. These shortcuts work while the Clips timeline has focus:

| Action | Shortcut | Result |
| --- | --- | --- |
| Duplicate | Ctrl+D | Inserts a copy immediately after the selected clip's current end. |
| Copy | Ctrl+C | Copies the selected clip and its timing, trim, playback, blend and animated-property settings. |
| Paste | Ctrl+V | Inserts the copied clip at the playhead on the selected compatible motion track. |
| Delete | Delete | Removes the selected clip. |

Select the destination character or motion track before pasting. Human mocap can be pasted onto another prepared human. Animal and imported-model clips require a compatible skeleton and an available matching source animation; an incompatible paste leaves the scene unchanged and explains the reason in the status message. Duplicate and Paste preserve the original clip and can be undone. If the new clip extends beyond the current shot, the shot grows to include it, up to the 600-second limit.

The colored block is the active part of the clip. Grey extensions show recorded source data excluded by its IN/OUT trim. Drag the left edge to trim **IN**, or the right edge to trim **OUT**. The block label reports the actual source duration; hovering explains the source IN/OUT values and the trim action. Trimming changes which source data the clip uses, rather than adding captured motion.

- With **Loop** enabled and a constant playback rate, marks inside the active block show repeat boundaries. Repeats reuse the same recording.
- With Loop disabled and a constant playback rate, extending the clip past the source end displays a **HOLD** segment: the last recorded pose holds there.
- When playback rate or source offset is animated, grey tails are a projection using the rate at each boundary. The reported source duration remains the actual recording length; a paused boundary has no finite tail projection.

If the source extends beyond the visible shot, select the clip and click **Fit source**. This widens the timeline to show its unused source data, including data before the shot start or after its end. The button becomes **Shot range**; click it to return to the shot view. This changes the timeline view without changing the shot or its export range.

## Graph editing

Select one or more property rows, then choose Graph. XYZ curves are independent. Position uses metres, rotation uses degrees, and scalar properties retain their own units. The speed view is the signed derivative of the selected value, in units per second. For a playback-rate property, its value is the rate and its derivative is the change of that rate.

- Drag a value-graph key to change time and value. Double-click empty graph space to add a key.
- Drag the incoming/outgoing tangent handles to adjust influence and slope. In the speed graph, handles change the underlying key velocities.
- Use the **Time**, **Value** and **Speed** fields for exact selected-key edits.
- The interpolation menu and key context menu offer Linear, Bezier, Ease in/out, Stop, Hold, Auto and Flat. Tangents can be broken or unified.
- Wheel zooms time and values, Alt+wheel only time, Ctrl+wheel only values. Space+drag or middle-button drag pans, and the navigator's Fit controls frame the required range.
- Ctrl+C / Ctrl+V copies and pastes selected keys at the playhead. Ctrl+D duplicates selected animation when the animation editor has focus: each selected key gets a copy one frame later on its own curve, and the clipboard is left as it was. When the selection already reaches the last frame of the shot, nothing is duplicated and the status line says so. The graph and dope sheet share the clipboard.

Linear keeps a constant interval rate. Bezier allows independent weighted handles and overshoot within the property's valid range. Ease in/out accelerates and settles. Stop settles at the interval ends. Hold keeps a value until the next key. Auto computes smooth tangents; Flat zeroes the selected tangents. Rotation channels retain authored turns: 0 to 720 degrees is two turns.

## Other scene properties

Expand **Animate parameters** in Properties, or browse the object's property hierarchy below. Each property has a key action. The system covers:

- Position, Rotation and Scale XYZ on objects and cameras, plus final camera correction axes.
- Prepared human/animal joint correction XYZ and pelvis/root offset XYZ, layered over source animation.
- Object visibility, labels and sketch-color RGB.
- Light intensity, color, range, enabled state and shadow switch.
- Camera focal length, Follow / Look at offsets and smoothness, native movement parameters, camera path/aim point coordinates, and camera-reference display values.
- Scene background, brightness, ground height/opacity/visibility, labels and studio light switch.
- Path settings, control-point coordinates and **Path progress**.
- Motion playback rate, source offset, blend-in, loop and in-place flags.

Discrete values use held keys. Parameters have valid ranges, such as opacity 0-1. Project image dimensions/FPS, file paths, asset/rig topology, names and clip IN/OUT scheduling remain document/editing operations rather than value curves.

## Paths and motion time

**Path progress** is a normalized 0-1 curve driving travel along the route. A key of 0 is the beginning and 1 the end. Its easing changes travel speed. When progress keys are absent, the authored waypoint arrivals control travel. Travel-duration changes rescale arrival timing. Path geometry and final manual corrections remain separate.

Animated mocap playback rate is integrated over time. It does not multiply absolute time by the instantaneous rate, so easing the rate avoids source-time jumps. A keyed rate of zero freezes the motion exactly. Source offset also provides a time-remapping adjustment. The native animal and human BVH runtimes use the same clock as tracking cameras. Clip start/end/source scale remain editorial settings.

Entering Pose preserves the source clips. Existing IK edits update split joint channels when present; pose Reset edits restores the session's correction baseline. Applying a static pose clears the figure's body-correction animation as before.

## States and keys

A value that a scene state or a camera exception holds stays the same for the whole shot, above the keys. The keys are kept and show again when the change is switched off or another state is chosen. The tooltip of a property says what decides its value.

## Hand-overs of props

An object can change what holds it during the shot. In **Attach / Parent**, turn on **Change from the playhead on** and choose a parent: from the current frame on, the object is held by it, without a jump. Choose **None (world)** at a later time to let it go. The section lists all hand-overs with their times.

The lane **held by** in **Clips** shows who holds the object. Drag a boundary to change the time; the object still changes hands without a jump and the motion after it stays. In the dope sheet, a hand-over moves with the transform keys at its time.

While an object is held, its transform values are relative to the holder. Keys before and after a hand-over never blend with each other.

**File > Import object motion…** writes calculated motion from a JSON file into ordinary keys. The format is in [the agent guide](MCP-AGENT-GUIDE.md#import-calculated-motion).

## Persistence and export

Curves are serialized separately from base values. Scrubbing, playback and export evaluate the curves without baking sampled values into the saved document. Undo and Save As include the channels. Existing grouped XYZ and quaternion corrections remain usable; editing an axis materializes its own curve while untouched axes retain their prior source.

Color, depth and pose export evaluate the same absolute time. The shot manifest includes property-animation data for scene objects, motion clips, cameras and scene settings. Bounds caching and visible-object tracking account for animated properties. The existing Vividia handoff and manual export workflow remain available.

## Scope

This is an animation system for the scene properties and prepared rigs exposed by GoPrevis. It adds the property, curve and timeline workflows requested here. Mesh modeling, creating arbitrary rigs, shape keys, expressions/drivers, simulation baking and a general NLA/constraint editor are separate DCC capabilities and are not introduced by this version. It should not be described as feature-equivalent to all of Blender or Maya.

Runtime and UI checks cover independent axes, multi-turn rotation, graph and dope-sheet input, animation above mocap and paths, integrated source time, original-inspector edits, Undo, save/reopen, legacy projects, responsive layouts and real color/depth/pose exports. Exact results for the delivered build are recorded in VALIDATION.md.
