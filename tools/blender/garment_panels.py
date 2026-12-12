"""Create two weighted field garment panels on the active skinned mesh in Object Mode.

With the VRM Add-on enabled, paint two disjoint mask groups covering the panels.
Choose a retained bone near the attachment seam. For example, in the Blender console:

    import garment_panels
    garment_panels.add_panels(18, "Cardigan.L", "Cardigan.R")

The seam band closest to the parent stays fixed; mask weights control the transfer
towards the loose hem. Adjust the resulting weights and VRM 1.0 springs as needed.
"""

import bpy
from mathutils import Vector


def _plan_panel(mesh, mask, parent, to_armature, deform_groups):
    points = []
    axis = parent.tail_local - parent.head_local
    for vertex in mesh.data.vertices:
        weights = {item.group: item.weight for item in vertex.groups if item.weight > 0}
        if mask.index not in weights:
            continue
        point = to_armature @ vertex.co
        along = min(1.0, max(0.0, (point - parent.head_local).dot(axis) / axis.length_squared))
        distance = (point - (parent.head_local + along * axis)).length
        points.append((distance, point, vertex.index, weights))
    if len(points) < 2:
        raise ValueError(f"Paint both the attachment and the hem in '{mask.name}'.")
    near = min(point[0] for point in points)
    far = max(point[0] for point in points)
    if far - near < 1e-6:
        raise ValueError(f"'{mask.name}' needs a seam near the parent and a hem farther away.")
    band = (far - near) * 0.2

    def center(positions):
        return sum(positions, Vector()) / len(positions)

    head = center([point for distance, point, _, _ in points if distance <= near + band])
    tail = center([point for distance, point, _, _ in points if distance >= far - band])
    if (tail - head).length < 1e-6:
        raise ValueError(f"'{mask.name}' has coincident hinge and hem centers.")

    transfers = []
    for distance, _, index, weights in points:
        if distance <= near + band:
            continue
        amount = 0.8 * weights[mask.index] * (distance - near - band) / (far - near - band)
        old = [(deform_groups[group], weight) for group, weight in weights.items() if group in deform_groups]
        if len(old) > 3 or abs(sum(weight for _, weight in old) - 1.0) > 0.001:
            raise ValueError(f"Vertex {index} needs normalized skinning and a free fourth influence.")
        if any(group.lock_weight for group, _ in old):
            raise ValueError(f"Vertex {index} uses a locked bone group.")
        transfers.append((index, old, amount))
    return head, tail, transfers, {index for _, _, index, _ in points}


def add_panels(parent_bone, left_mask, right_mask):
    """Append two spring chains and their skin weights. Return the two driven bone names."""
    mesh = bpy.context.object
    if mesh is None or mesh.type != "MESH" or mesh.mode != "OBJECT":
        raise ValueError("Make the skinned mesh active in Object Mode.")
    modifiers = [mod for mod in mesh.modifiers if mod.type == "ARMATURE"]
    if len(modifiers) != 1 or modifiers[0].object is None or not modifiers[0].use_vertex_groups:
        raise ValueError("Select a mesh with one armature modifier using vertex groups.")
    armature = modifiers[0].object
    if mesh.data.users != 1 or armature.data.users != 1 or not mesh.data.is_editable or not armature.data.is_editable:
        raise ValueError("The mesh and armature need editable single-user data.")
    extension = getattr(armature.data, "vrm_addon_extension", None)
    if extension is None:
        raise RuntimeError("Enable the VRM Add-on for Blender.")
    if isinstance(parent_bone, int):
        matches = [bone.name for bone in armature.data.bones if bone.get("FF8_bone_index", armature.pose.bones[bone.name].get("FF8_bone_index")) == parent_bone]
        if parent_bone < 0 or len(matches) != 1:
            raise ValueError(f"Native joint {parent_bone} must identify exactly one exported bone.")
        parent_bone = matches[0]
    parent = armature.data.bones.get(parent_bone)
    if parent is None or (parent.tail_local - parent.head_local).length < 1e-6:
        raise ValueError("Select a parent bone with a nonzero rest length.")
    if left_mask == right_mask:
        raise ValueError("Choose two separate garment mask groups.")
    deform_groups = {group.index: group for group in mesh.vertex_groups if (bone := armature.data.bones.get(group.name)) and bone.use_deform}
    to_armature = armature.matrix_world.inverted() @ mesh.matrix_world
    plans = []
    for mask_name in (left_mask, right_mask):
        mask = mesh.vertex_groups.get(mask_name)
        if mask is None or armature.data.bones.get(mask_name):
            raise ValueError(f"'{mask_name}' must be an existing mask separate from the bone groups.")
        name = mask_name + ".spring"
        tip = name + ".tip"
        for generated in (name, tip):
            if len(generated.encode("utf-8")) > 63 or armature.data.bones.get(generated) or mesh.vertex_groups.get(generated):
                raise ValueError(f"Choose an unused bone and group name of up to 63 bytes for '{generated}'.")
            if any(bone.get("memoria_joint") == generated for bone in armature.data.bones):
                raise ValueError(f"The armature already contains the memoria_joint ID '{generated}'.")
        plans.append((name, tip, *_plan_panel(mesh, mask, parent, to_armature, deform_groups)))
    if plans[0][-1] & plans[1][-1]:
        raise ValueError("Paint the two garment masks on disjoint vertices.")

    settings = extension.spring_bone1
    initial_count = len(settings.springs)
    previous_version = extension.spec_version
    selected = list(bpy.context.selected_objects)
    created_groups = []
    changed_weights = []
    created_bones = []
    try:
        for obj in selected:
            obj.select_set(False)
        armature.select_set(True)
        bpy.context.view_layer.objects.active = armature
        bpy.ops.object.mode_set(mode="EDIT")
        for name, tip, head, tail, _, _ in plans:
            bones = armature.data.edit_bones
            joint = bones.new(name)
            created_bones.append(name)
            joint.head, joint.tail = head, tail
            joint.parent = bones[parent_bone]
            terminal = bones.new(tip)
            created_bones.append(tip)
            terminal.head, terminal.tail = tail, tail + (tail - head) * 0.2
            terminal.parent = joint
            terminal.use_deform = False
        bpy.ops.object.mode_set(mode="OBJECT")
        extension.spec_version = "1.0"
        for name, tip, _, _, transfers, _ in plans:
            for bone_name in (name, tip):
                armature.data.bones[bone_name]["memoria_joint"] = bone_name
            group = mesh.vertex_groups.new(name=name)
            created_groups.append(group)
            for index, old, amount in transfers:
                for source, weight in old:
                    changed_weights.append((source, index, weight))
                    source.add([index], weight * (1.0 - amount), "REPLACE")
                group.add([index], amount, "REPLACE")
            spring = settings.add_spring()
            spring.vrm_name = name
            joint = spring.add_joint()
            joint.node.bone_name = name
            joint.stiffness = 1.0
            joint.drag_force = 0.5
            spring.add_joint().node.bone_name = tip
    except Exception:
        if armature.mode == "EDIT":
            bpy.ops.object.mode_set(mode="OBJECT")
        while len(settings.springs) > initial_count:
            settings.springs.remove(len(settings.springs) - 1)
        extension.spec_version = previous_version
        for source, index, weight in changed_weights:
            source.add([index], weight, "REPLACE")
        for group in reversed(created_groups):
            mesh.vertex_groups.remove(group)
        if created_bones:
            bpy.ops.object.mode_set(mode="EDIT")
            for name in reversed(created_bones):
                bone = armature.data.edit_bones.get(name)
                if bone:
                    armature.data.edit_bones.remove(bone)
            bpy.ops.object.mode_set(mode="OBJECT")
        raise
    finally:
        armature.select_set(False)
        for obj in selected:
            obj.select_set(True)
        bpy.context.view_layer.objects.active = mesh
    return tuple(plan[0] for plan in plans)
