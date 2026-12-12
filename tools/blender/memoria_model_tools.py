"""Blender add-on for transferring a reference rig onto a mesh in object space."""

bl_info = {
    "name": "Memoria Model Tools",
    "author": "Memoria contributors",
    "version": (1, 0, 0),
    "blender": (4, 2, 0),
    "location": "View3D > Sidebar > Memoria",
    "category": "Rigging",
}

import bpy
from mathutils.bvhtree import BVHTree
from mathutils.interpolate import poly_3d_calc


def transfer_weights(reference, target, collection):
    if reference == target or reference.type != "MESH" or target.type != "MESH":
        raise ValueError("Choose two different meshes.")
    armature = reference.find_armature()
    if armature is None:
        raise ValueError("The reference mesh needs an armature.")
    if target.find_armature() is not None:
        raise ValueError("Select an unrigged target mesh.")
    reference.data.calc_loop_triangles()
    triangles = [tuple(face.vertices) for face in reference.data.loop_triangles]
    if not triangles or not target.data.vertices:
        raise ValueError("Both meshes need geometry.")
    positions = [reference.matrix_world @ vertex.co for vertex in reference.data.vertices]
    tree = BVHTree.FromPolygons(positions, triangles, all_triangles=True)
    deform = {bone.name for bone in armature.data.bones if bone.use_deform}
    groups = {group.index: group.name for group in reference.vertex_groups if group.name in deform}
    weights = []
    for vertex in target.data.vertices:
        point, _, face, _ = tree.find_nearest(target.matrix_world @ vertex.co)
        if face is None:
            raise ValueError("No reference surface was found.")
        corners = triangles[face]
        factors = poly_3d_calc([positions[index] for index in corners], point)
        total = {}
        for index, factor in zip(corners, factors):
            for source in reference.data.vertices[index].groups:
                name = groups.get(source.group)
                if name is not None:
                    total[name] = total.get(name, 0.0) + max(0.0, factor) * source.weight
        strongest = sorted(((value, name) for name, value in total.items() if value > 0), reverse=True)[:4]
        weight_sum = sum(value for value, _ in strongest)
        if not weight_sum:
            raise ValueError(f"No deform weights near target vertex {vertex.index}.")
        weights.append([(name, value / weight_sum) for value, name in strongest])

    result = target.copy()
    result.data = target.data.copy()
    result.name = target.name + " (rigged)"
    try:
        collection.objects.link(result)
        world = target.matrix_world.copy()
        result.parent = armature
        result.matrix_world = world
        for group in list(result.vertex_groups):
            if group.name in deform:
                result.vertex_groups.remove(group)
        dest = {}
        for index, influences in enumerate(weights):
            for name, value in influences:
                if name not in dest:
                    dest[name] = result.vertex_groups.new(name=name)
                dest[name].add([index], value, "REPLACE")
        modifier = result.modifiers.new("Armature", "ARMATURE")
        modifier.object = armature
    except Exception:
        mesh = result.data
        bpy.data.objects.remove(result, do_unlink=True)
        bpy.data.meshes.remove(mesh)
        raise
    return result


class MEMORIA_OT_transfer_weights(bpy.types.Operator):
    bl_idname = "memoria.transfer_model_weights"
    bl_label = "Create rigged copy"
    bl_description = "Transfer deformation from the closest surface of the reference mesh"
    bl_options = {"REGISTER", "UNDO"}

    @classmethod
    def poll(cls, context):
        return context.mode == "OBJECT" and context.object is not None and context.object.type == "MESH"

    def execute(self, context):
        reference = context.scene.memoria_weight_reference
        if reference is None:
            self.report({"ERROR"}, "Select the reference mesh first.")
            return {"CANCELLED"}
        try:
            result = transfer_weights(reference, context.object, context.collection)
        except (ValueError, RuntimeError) as error:
            self.report({"ERROR"}, str(error))
            return {"CANCELLED"}
        for obj in context.selected_objects:
            obj.select_set(False)
        result.select_set(True)
        context.view_layer.objects.active = result
        self.report({"INFO"}, "Rigged copy created. Preview its deformation before export.")
        return {"FINISHED"}


class MEMORIA_PT_model_tools(bpy.types.Panel):
    bl_label = "Model rig"
    bl_idname = "MEMORIA_PT_model_tools"
    bl_space_type = "VIEW_3D"
    bl_region_type = "UI"
    bl_category = "Memoria"

    def draw(self, context):
        self.layout.prop(context.scene, "memoria_weight_reference", text="Reference mesh")
        self.layout.operator(MEMORIA_OT_transfer_weights.bl_idname)


def register():
    bpy.utils.register_class(MEMORIA_OT_transfer_weights)
    bpy.utils.register_class(MEMORIA_PT_model_tools)
    bpy.types.Scene.memoria_weight_reference = bpy.props.PointerProperty(type=bpy.types.Object, poll=lambda self, obj: obj.type == "MESH" and obj.find_armature() is not None)


def unregister():
    del bpy.types.Scene.memoria_weight_reference
    bpy.utils.unregister_class(MEMORIA_PT_model_tools)
    bpy.utils.unregister_class(MEMORIA_OT_transfer_weights)


if __name__ == "__main__":
    register()
