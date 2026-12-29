using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]

namespace Aibou.Plugin.Jolt;

internal static unsafe partial class JoltNativeMethods
{
    static JoltNativeMethods()
    {
        if (!OperatingSystem.IsBrowser())
        {
            NativeLibrary.SetDllImportResolver(typeof(JoltNativeMethods).Assembly, ResolveNativeLibrary);
        }
    }

    private static nint ResolveNativeLibrary(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (!string.Equals(libraryName, "aibou_jolt", StringComparison.Ordinal))
        {
            return nint.Zero;
        }

        string fileName = OperatingSystem.IsWindows()
            ? "aibou_jolt.dll"
            : OperatingSystem.IsMacOS() ? "libaibou_jolt.dylib" : "libaibou_jolt.so";
        string path = Path.Combine(AppContext.BaseDirectory, fileName);
        return NativeLibrary.TryLoad(path, out nint handle) ? handle : nint.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltVec3
    {
        public float X;
        public float Y;
        public float Z;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltQuat
    {
        public float X;
        public float Y;
        public float Z;
        public float W;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct JoltBodyState
    {
        public JoltVec3 Position;
        public JoltQuat Rotation;
        public JoltVec3 LinearVelocity;
        public JoltVec3 AngularVelocity;
        public byte Awake;
        public fixed byte Reserved[7];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltTransform
    {
        public ulong Handle;
        public JoltVec3 Position;
        public JoltQuat Rotation;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct JoltContactEvent
    {
        public ulong BodyA;
        public ulong BodyB;
        public uint Type;
        public JoltVec3 Normal;
        public float PenetrationDepth;
        public byte IsSensor;
        public fixed byte Reserved[3];
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltRaycastHit
    {
        public ulong Body;
        public JoltVec3 Point;
        public JoltVec3 Normal;
        public float Fraction;
        public ulong UserData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltBodyDesc
    {
        public uint ShapeKind;
        public uint MotionType;
        public JoltVec3 HalfExtents;
        public float Radius;
        public float HalfHeight;
        public JoltVec3 Position;
        public JoltQuat Rotation;
        public float Restitution;
        public float Friction;
        public byte IsSensor;
        public byte UseCcd;
        public byte Layer;
        public byte Reserved;
        public ulong UserData;
        public float GravityFactor;
        public float Mass;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct JoltCharacterDesc
    {
        public float Radius;
        public float HalfHeight;
        public JoltVec3 Position;
        public float MaxSlopeAngle;
        public float StepHeight;
        public float Mass;
        public float MaxStrength;
        public byte Layer;
        public byte InnerBodyLayer;
        public fixed byte Reserved[6];
        public JoltVec3 Up;
        public ulong UserData;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct JoltClothDesc
    {
        public JoltVec3 Position;
        public int GridWidth;
        public int GridHeight;
        public float Spacing;
        public byte PinTopCorners;
        public fixed byte Reserved[3];
        public float Compliance;
        public uint SolverIterations;
        public float Friction;
        public float Restitution;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct JoltJointDrive
    {
        public JoltQuat TargetLocal;
        public float Stiffness;
        public float Damping;
        public float MaxTorque;
        public uint Mode;
    }

#if BROWSER_WASM
    private const string LibraryName = "__Internal";
#else
    private const string LibraryName = "aibou_jolt";
#endif

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint WorldCreate(JoltVec3* gravity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_destroy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDestroy(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_gravity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetGravity(nint world, JoltVec3 gravity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_gravity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetGravity(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_body_count")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint WorldGetBodyCount(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_active_body_count")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint WorldGetActiveBodyCount(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_active_soft_body_count")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint WorldGetActiveSoftBodyCount(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_constraint_count")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint WorldGetConstraintCount(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_layer_collision")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetLayerCollision(nint world, byte layerA, byte layerB, byte enabled);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_ignore_collision")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldIgnoreCollision(nint world, ulong bodyA, ulong bodyB, byte ignore);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_step")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldStep(nint world, float deltaTimeSeconds);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_shift_origin")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldShiftOrigin(nint world, JoltVec3 delta);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_read_body_states")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nuint WorldReadBodyStates(nint world, ulong* handles, nuint count, JoltBodyState* states);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_read_dynamic_transforms")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nuint WorldReadDynamicTransforms(nint world, JoltTransform* transforms, nuint capacity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_write_body_states")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nuint WorldWriteBodyStates(nint world, ulong* handles, nuint count, JoltBodyState* states);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateBody(nint world, JoltBodyDesc* desc);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_triangle_mesh_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateTriangleMeshBody(nint world, JoltVec3* vertices, nuint vertexCount, uint* indices, nuint indexCount, JoltVec3 position, JoltQuat rotation, float friction, float restitution, byte layer, ulong userData);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_convex_hull_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateConvexHullBody(nint world, JoltVec3* points, nuint pointCount, uint motionType, JoltVec3 position, JoltQuat rotation, float friction, float restitution, byte layer, ulong userData);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_cloth")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateCloth(nint world, JoltClothDesc* desc);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_destroy_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDestroyBody(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_is_awake")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte WorldIsAwake(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_position")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetPosition(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_rotation")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltQuat WorldGetRotation(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_position_rotation")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetPositionRotation(nint world, ulong handle, JoltVec3 position, JoltQuat rotation);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_linear_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetLinearVelocity(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_linear_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetLinearVelocity(nint world, ulong handle, JoltVec3 velocity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_angular_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetAngularVelocity(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_angular_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetAngularVelocity(nint world, ulong handle, JoltVec3 velocity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_move_kinematic")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldMoveKinematic(nint world, ulong handle, JoltVec3 position, JoltQuat rotation, float deltaTimeSeconds);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_gravity_factor")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetGravityFactor(nint world, ulong handle, float factor);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_activate_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldActivateBody(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_deactivate_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDeactivateBody(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_user_data")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldGetUserData(nint world, ulong handle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_add_force")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldAddForce(nint world, ulong handle, JoltVec3 force);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_add_impulse")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldAddImpulse(nint world, ulong handle, JoltVec3 impulse);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_add_angular_impulse")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldAddAngularImpulse(nint world, ulong handle, JoltVec3 impulse);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_character")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateCharacter(nint world, JoltCharacterDesc* desc, ulong* innerBodyHandle);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_update_character")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldUpdateCharacter(nint world, ulong character, float deltaTimeSeconds, JoltVec3 desiredVelocity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_character_position")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetCharacterPosition(nint world, ulong character);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_character_position")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetCharacterPosition(nint world, ulong character, JoltVec3 position);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_character_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial JoltVec3 WorldGetCharacterVelocity(nint world, ulong character);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_character_velocity")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetCharacterVelocity(nint world, ulong character, JoltVec3 velocity);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_character_ground_state")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint WorldGetCharacterGroundState(nint world, ulong character);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_character_up")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetCharacterUp(nint world, ulong character, JoltVec3 up);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_character_inner_body")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldGetCharacterInnerBody(nint world, ulong character);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_destroy_character")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDestroyCharacter(nint world, ulong character);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_create_constraint")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldCreateConstraint(nint world, uint type, ulong bodyA, ulong bodyB, float* values);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_set_joint_drive")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldSetJointDrive(nint world, ulong constraint, JoltJointDrive* drive);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_destroy_constraint")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDestroyConstraint(nint world, ulong constraint);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_try_raycast")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte WorldTryRaycast(nint world, JoltVec3 origin, JoltVec3 direction, float maxDistance, uint layerMask, ulong ignore0, ulong ignore1, byte includeSensors, out JoltRaycastHit hit);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_try_dequeue_contact")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial byte WorldTryDequeueContact(nint world, out JoltContactEvent contact);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_get_dropped_contact_count")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial ulong WorldGetDroppedContactCount(nint world);

    [LibraryImport(LibraryName, EntryPoint = "aibou_jolt_world_drain_contacts")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void WorldDrainContacts(nint world);
}
