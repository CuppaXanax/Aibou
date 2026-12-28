#include "aibou_jolt.h"

#include <Jolt/Jolt.h>
#include <Jolt/Core/Factory.h>
#include <Jolt/Core/JobSystemThreadPool.h>
#include <Jolt/Core/TempAllocator.h>
#include <Jolt/RegisterTypes.h>
#include <Jolt/Physics/Body/Body.h>
#include <Jolt/Physics/Body/BodyCreationSettings.h>
#include <Jolt/Physics/Body/BodyInterface.h>
#include <Jolt/Physics/Body/BodyLock.h>
#include <Jolt/Physics/Character/CharacterVirtual.h>
#include <Jolt/Physics/Collision/BroadPhase/BroadPhaseLayer.h>
#include <Jolt/Physics/Collision/CollisionCollectorImpl.h>
#include <Jolt/Physics/Collision/CastResult.h>
#include <Jolt/Physics/Collision/NarrowPhaseQuery.h>
#include <Jolt/Physics/Collision/RayCast.h>
#include <Jolt/Physics/Collision/Shape/BoxShape.h>
#include <Jolt/Physics/Collision/Shape/CapsuleShape.h>
#include <Jolt/Physics/Collision/Shape/ConvexHullShape.h>
#include <Jolt/Physics/Collision/Shape/MeshShape.h>
#include <Jolt/Physics/Collision/Shape/SphereShape.h>
#include <Jolt/Physics/Constraints/DistanceConstraint.h>
#include <Jolt/Physics/Constraints/HingeConstraint.h>
#include <Jolt/Physics/Constraints/PointConstraint.h>
#include <Jolt/Physics/Constraints/SwingTwistConstraint.h>
#include <Jolt/Physics/PhysicsSystem.h>
#include <Jolt/Physics/SoftBody/SoftBodyCreationSettings.h>
#include <Jolt/Physics/SoftBody/SoftBodySharedSettings.h>

#include <algorithm>
#include <array>
#include <atomic>
#include <cmath>
#include <cstdint>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>

using namespace JPH;

namespace {

constexpr uint32_t kLayerCount = 16;
constexpr uint32_t kEventCapacity = 4096;
constexpr uint32_t kBodyCapacity = 65536;
constexpr uint32_t kBodyPairCapacity = 65536;
constexpr uint32_t kContactCapacity = 10240;

int JobThreadCount()
{
#if defined(__EMSCRIPTEN__)
    return 0;
#else
    const unsigned int hardware_threads = std::thread::hardware_concurrency();
    return hardware_threads > 1 ? int(std::min(hardware_threads - 1, 8u)) : 0;
#endif
}

std::mutex g_joltMutex;
uint32_t g_joltWorldCount = 0;

void AcquireJolt()
{
    std::lock_guard<std::mutex> lock(g_joltMutex);
    if (g_joltWorldCount++ == 0)
    {
        RegisterDefaultAllocator();
        Factory::sInstance = new Factory();
        RegisterTypes();
    }
}

void ReleaseJolt()
{
    std::lock_guard<std::mutex> lock(g_joltMutex);
    if (--g_joltWorldCount == 0)
    {
        UnregisterTypes();
        delete Factory::sInstance;
        Factory::sInstance = nullptr;
    }
}

struct JoltLifetime
{
    JoltLifetime() { AcquireJolt(); }
    ~JoltLifetime() { ReleaseJolt(); }
};

Vec3 ToJolt(aibou_jolt_vec3 value)
{
    return Vec3(value.x, value.y, value.z);
}

Quat ToJolt(aibou_jolt_quat value)
{
    return Quat(value.x, value.y, value.z, value.w);
}

aibou_jolt_vec3 FromJolt(Vec3Arg value)
{
    return { value.GetX(), value.GetY(), value.GetZ() };
}

aibou_jolt_quat FromJolt(QuatArg value)
{
    return { value.GetX(), value.GetY(), value.GetZ(), value.GetW() };
}

uint64_t MakePairKey(uint32_t id_a, uint32_t id_b)
{
    if (id_a > id_b)
    {
        std::swap(id_a, id_b);
    }
    return (uint64_t(id_a) << 32) | id_b;
}

class LayerPairFilter final : public ObjectLayerPairFilter
{
public:
    LayerPairFilter()
    {
        for (auto& row : mEnabled)
        {
            row.fill(true);
        }
    }

    bool ShouldCollide(ObjectLayer first, ObjectLayer second) const override
    {
        if ((first & 1) == 0 && (second & 1) == 0)
        {
            return false;
        }
        return mEnabled[(first >> 1) & 0x0f][(second >> 1) & 0x0f];
    }

    void Set(uint8_t first, uint8_t second, bool enabled)
    {
        mEnabled[first][second] = enabled;
        mEnabled[second][first] = enabled;
    }

private:
    std::array<std::array<bool, kLayerCount>, kLayerCount> mEnabled{};
};

class BroadPhaseLayers final : public BroadPhaseLayerInterface
{
public:
    uint GetNumBroadPhaseLayers() const override { return 2; }

    BroadPhaseLayer GetBroadPhaseLayer(ObjectLayer layer) const override
    {
        return BroadPhaseLayer((layer & 1) == 0 ? 0 : 1);
    }
};

class ObjectVsBroadPhaseFilter final : public ObjectVsBroadPhaseLayerFilter
{
public:
    explicit ObjectVsBroadPhaseFilter(const LayerPairFilter& pairs) : mPairs(pairs) { }

    bool ShouldCollide(ObjectLayer object_layer, BroadPhaseLayer broad_phase_layer) const override
    {
        for (uint32_t logical_layer = 0; logical_layer < kLayerCount; ++logical_layer)
        {
            const ObjectLayer candidate = ObjectLayer(logical_layer * 2 + broad_phase_layer.GetValue());
            if (mPairs.ShouldCollide(object_layer, candidate))
            {
                return true;
            }
        }
        return false;
    }

private:
    const LayerPairFilter& mPairs;
};

struct BodyRecord
{
    BodyID id;
    RefConst<Shape> shape;
    bool is_soft_body = false;
};

struct ContactPair
{
    uint32_t reference_count = 0;
    uint64_t handle_a = 0;
    uint64_t handle_b = 0;
    bool is_sensor = false;
};

struct ConstraintRecord
{
    Ref<TwoBodyConstraint> constraint;
    BodyID body_a;
    BodyID body_b;
    aibou_jolt_joint_drive drive{};
};

}

struct CharacterRecord
{
    std::unique_ptr<CharacterVirtual> character;
    Ref<Shape> standing_shape;
    Ref<Shape> inner_shape;
    float step_height = 0.35f;
    ObjectLayer object_layer = 1;
    uint64_t inner_handle = 0;
};

struct aibou_jolt_world final : ContactListener
{
    JoltLifetime lifetime;
    LayerPairFilter pairs;
    BroadPhaseLayers broad_phase_layers;
    ObjectVsBroadPhaseFilter object_vs_broad_phase;
    PhysicsSystem physics;
    TempAllocatorImpl temp_allocator{ 10 * 1024 * 1024 };
    JobSystemThreadPool jobs{ 2048, 8, JobThreadCount() };

    std::unordered_map<uint64_t, BodyRecord> bodies;
    std::unordered_map<uint64_t, BodyID> handles_to_ids;
    std::unordered_map<uint32_t, uint64_t> ids_to_handles;
    std::unordered_map<uint64_t, ConstraintRecord> constraints;
    std::unordered_map<uint64_t, CharacterRecord> characters;
    std::unordered_set<uint64_t> ignored_pairs;
    std::unordered_map<uint64_t, ContactPair> active_pairs;
    std::array<aibou_jolt_contact_event, kEventCapacity> events{};
    size_t event_head = 0;
    size_t event_count = 0;
    mutable std::mutex body_mutex;
    mutable std::mutex ignored_mutex;
    mutable std::mutex contact_mutex;
    std::atomic<uint64_t> dropped_contacts{ 0 };
    uint64_t next_body_handle = 1;
    uint64_t next_constraint_handle = 1;
    uint64_t next_character_handle = 1;

    explicit aibou_jolt_world(aibou_jolt_vec3 gravity) : object_vs_broad_phase(pairs)
    {
        active_pairs.reserve(1024);
        physics.Init(kBodyCapacity, 0, kBodyPairCapacity, kContactCapacity,
            broad_phase_layers, object_vs_broad_phase, pairs);
        physics.SetGravity(ToJolt(gravity));
        physics.SetContactListener(this);
    }

    ~aibou_jolt_world() override
    {
        physics.SetContactListener(nullptr);
        characters.clear();
        for (const auto& entry : constraints)
        {
            physics.RemoveConstraint(entry.second.constraint);
        }
        constraints.clear();
        for (const auto& entry : bodies)
        {
            physics.GetBodyInterface().RemoveBody(entry.second.id);
            physics.GetBodyInterface().DestroyBody(entry.second.id);
        }
        bodies.clear();
        handles_to_ids.clear();
        ids_to_handles.clear();
    }

    bool IsIgnored(uint32_t first, uint32_t second) const
    {
        std::lock_guard<std::mutex> lock(ignored_mutex);
        return ignored_pairs.find(MakePairKey(first, second)) != ignored_pairs.end();
    }

    BodyID GetBodyId(uint64_t handle) const
    {
        const auto found = handles_to_ids.find(handle);
        return found == handles_to_ids.end() ? BodyID() : found->second;
    }

    uint64_t GetHandle(uint32_t id) const
    {
        std::lock_guard<std::mutex> lock(body_mutex);
        const auto found = ids_to_handles.find(id);
        return found == ids_to_handles.end() ? 0 : found->second;
    }

    void QueueEvent(const aibou_jolt_contact_event& event)
    {
        if (event_count == kEventCapacity)
        {
            dropped_contacts.fetch_add(1, std::memory_order_relaxed);
            return;
        }
        events[(event_head + event_count) % kEventCapacity] = event;
        ++event_count;
    }

    void EmitRemovedForBody(uint32_t raw_id)
    {
        std::lock_guard<std::mutex> lock(contact_mutex);
        for (auto it = active_pairs.begin(); it != active_pairs.end();)
        {
            const uint32_t first = uint32_t(it->first >> 32);
            const uint32_t second = uint32_t(it->first);
            if (first != raw_id && second != raw_id)
            {
                ++it;
                continue;
            }

            aibou_jolt_contact_event event{};
            event.body_a = it->second.handle_a;
            event.body_b = it->second.handle_b;
            event.type = AIBOU_JOLT_CONTACT_REMOVED;
            event.is_sensor = it->second.is_sensor ? 1 : 0;
            QueueEvent(event);
            it = active_pairs.erase(it);
        }
    }

    ValidateResult OnContactValidate(const Body& body_a, const Body& body_b,
        RVec3Arg, const CollideShapeResult&) override
    {
        return IsIgnored(body_a.GetID().GetIndexAndSequenceNumber(),
            body_b.GetID().GetIndexAndSequenceNumber())
            ? ValidateResult::RejectAllContactsForThisBodyPair
            : ValidateResult::AcceptAllContactsForThisBodyPair;
    }

    void OnContactAdded(const Body& body_a, const Body& body_b,
        const ContactManifold& manifold, ContactSettings&) override
    {
        const uint32_t id_a = body_a.GetID().GetIndexAndSequenceNumber();
        const uint32_t id_b = body_b.GetID().GetIndexAndSequenceNumber();
        const uint64_t key = MakePairKey(id_a, id_b);
        const uint64_t handle_a = GetHandle(id_a);
        const uint64_t handle_b = GetHandle(id_b);
        std::lock_guard<std::mutex> lock(contact_mutex);
        auto found = active_pairs.find(key);
        if (found != active_pairs.end())
        {
            ++found->second.reference_count;
            return;
        }

        const bool sensor = body_a.IsSensor() || body_b.IsSensor();
        active_pairs.emplace(key, ContactPair{ 1, handle_a, handle_b, sensor });
        aibou_jolt_contact_event event{};
        event.body_a = handle_a;
        event.body_b = handle_b;
        event.type = AIBOU_JOLT_CONTACT_ADDED;
        event.normal = FromJolt(manifold.mWorldSpaceNormal);
        event.penetration_depth = manifold.mPenetrationDepth;
        event.is_sensor = sensor ? 1 : 0;
        QueueEvent(event);
    }

    void OnContactRemoved(const SubShapeIDPair& pair) override
    {
        const uint64_t key = MakePairKey(pair.GetBody1ID().GetIndexAndSequenceNumber(),
            pair.GetBody2ID().GetIndexAndSequenceNumber());
        std::lock_guard<std::mutex> lock(contact_mutex);
        const auto found = active_pairs.find(key);
        if (found == active_pairs.end())
        {
            return;
        }
        if (--found->second.reference_count != 0)
        {
            return;
        }

        aibou_jolt_contact_event event{};
        event.body_a = found->second.handle_a;
        event.body_b = found->second.handle_b;
        event.type = AIBOU_JOLT_CONTACT_REMOVED;
        event.is_sensor = found->second.is_sensor ? 1 : 0;
        QueueEvent(event);
        active_pairs.erase(found);
    }
};

namespace {

class ExcludingBodyFilter final : public BodyFilter
{
public:
    ExcludingBodyFilter(const aibou_jolt_world& world, BodyID excluded)
        : mWorld(world), mExcluded(excluded) { }

    bool ShouldCollide(const BodyID& id) const override
    {
        return id != mExcluded && !mWorld.IsIgnored(mExcluded.GetIndexAndSequenceNumber(),
            id.GetIndexAndSequenceNumber());
    }

private:
    const aibou_jolt_world& mWorld;
    BodyID mExcluded;
};

class RayLayerFilter final : public ObjectLayerFilter
{
public:
    explicit RayLayerFilter(uint32_t mask) : mMask(mask == 0 ? UINT32_MAX : mask) { }

    bool ShouldCollide(ObjectLayer layer) const override
    {
        return (mMask & (1u << ((layer >> 1) & 0x0f))) != 0;
    }

private:
    uint32_t mMask;
};

class RayBodyFilter final : public BodyFilter
{
public:
    RayBodyFilter(BodyID ignore0, BodyID ignore1, bool include_sensors)
        : mIgnore0(ignore0), mIgnore1(ignore1), mIncludeSensors(include_sensors) { }

    bool ShouldCollide(const BodyID& id) const override
    {
        if (id == mIgnore0 || id == mIgnore1)
        {
            return false;
        }
        return true;
    }

    bool ShouldCollideLocked(const Body& body) const override
    {
        return mIncludeSensors || !body.IsSensor();
    }

private:
    BodyID mIgnore0;
    BodyID mIgnore1;
    bool mIncludeSensors;
};

uint64_t AddBody(aibou_jolt_world& world, Body* body, RefConst<Shape> shape, bool soft)
{
    if (body == nullptr)
    {
        return 0;
    }
    const uint64_t handle = world.next_body_handle++;
    const BodyID id = body->GetID();
    world.physics.GetBodyInterface().AddBody(id,
        body->GetMotionType() == EMotionType::Static ? EActivation::DontActivate : EActivation::Activate);
    world.bodies.emplace(handle, BodyRecord{ id, std::move(shape), soft });
    world.handles_to_ids.emplace(handle, id);
    {
        std::lock_guard<std::mutex> lock(world.body_mutex);
        world.ids_to_handles.emplace(id.GetIndexAndSequenceNumber(), handle);
    }
    return handle;
}

Ref<Shape> CreateShape(const aibou_jolt_body_desc& desc)
{
    switch (desc.shape_kind)
    {
    case 1:
        return Ref<Shape>(new SphereShape(desc.radius));
    case 2:
        return Ref<Shape>(new CapsuleShape(desc.half_height, desc.radius));
    default:
        return Ref<Shape>(new BoxShape(ToJolt(desc.half_extents)));
    }
}

BodyCreationSettings MakeBodySettings(const aibou_jolt_body_desc& desc, const Shape* shape)
{
    const EMotionType motion = desc.motion_type == 0 ? EMotionType::Static :
        desc.motion_type == 1 ? EMotionType::Kinematic : EMotionType::Dynamic;
    const ObjectLayer layer = ObjectLayer(uint32_t(desc.layer) * 2 +
        (motion == EMotionType::Static ? 0 : 1));
    BodyCreationSettings settings(shape, ToJolt(desc.position), ToJolt(desc.rotation), motion, layer);
    settings.mRestitution = desc.restitution;
    settings.mFriction = desc.friction;
    settings.mIsSensor = desc.is_sensor != 0;
    settings.mMotionQuality = desc.use_ccd ? EMotionQuality::LinearCast : EMotionQuality::Discrete;
    settings.mGravityFactor = desc.gravity_factor;
    settings.mUserData = desc.user_data;
    if (desc.mass > 0.0f && motion == EMotionType::Dynamic)
    {
        settings.mOverrideMassProperties = EOverrideMassProperties::CalculateInertia;
        settings.mMassPropertiesOverride.mMass = desc.mass;
    }
    return settings;
}

void RemoveConstraint(aibou_jolt_world& world, uint64_t handle)
{
    const auto found = world.constraints.find(handle);
    if (found == world.constraints.end())
    {
        return;
    }
    world.physics.RemoveConstraint(found->second.constraint);
    world.constraints.erase(found);
}

void RemoveConstraintsForBody(aibou_jolt_world& world, uint64_t handle)
{
    for (auto it = world.constraints.begin(); it != world.constraints.end();)
    {
        if (world.handles_to_ids.find(handle) != world.handles_to_ids.end() &&
            (it->second.body_a == world.handles_to_ids.at(handle) ||
             it->second.body_b == world.handles_to_ids.at(handle)))
        {
            world.physics.RemoveConstraint(it->second.constraint);
            it = world.constraints.erase(it);
        }
        else
        {
            ++it;
        }
    }
}

float EffectiveInverseInertia(Vec3Arg direction, Mat44Arg inverse_inertia)
{
    return std::max(0.0f, direction.Dot(inverse_inertia.Multiply3x3(direction)));
}

void ApplyJointDrives(aibou_jolt_world& world, float delta_time)
{
    if (delta_time <= 0.0f)
    {
        return;
    }
    constexpr float max_stiffness_stability = 0.45f;
    constexpr float max_damping_stability = 0.45f;
    BodyInterface& bodies = world.physics.GetBodyInterface();
    const float inverse_dt = 1.0f / delta_time;
    const float inverse_dt_squared = inverse_dt * inverse_dt;

    for (auto& entry : world.constraints)
    {
        ConstraintRecord& record = entry.second;
        const aibou_jolt_joint_drive& drive = record.drive;
        if (drive.mode == 0 || drive.max_torque <= 0.0f)
        {
            continue;
        }

        const bool dynamic_a = bodies.GetMotionType(record.body_a) == EMotionType::Dynamic;
        const bool dynamic_b = bodies.GetMotionType(record.body_b) == EMotionType::Dynamic;
        if (!dynamic_a && !dynamic_b)
        {
            continue;
        }

        const Quat rotation_a = bodies.GetRotation(record.body_a);
        const Quat rotation_b = bodies.GetRotation(record.body_b);
        const Vec3 relative_angular_velocity =
            bodies.GetAngularVelocity(record.body_b) - bodies.GetAngularVelocity(record.body_a);
        Vec3 world_error = Vec3::sZero();
        if (drive.mode == 1)
        {
            const Quat current_local = (rotation_a.Conjugated() * rotation_b).Normalized();
            Quat error = (ToJolt(drive.target_local) * current_local.Conjugated()).Normalized();
            if (error.GetW() < 0.0f)
            {
                error = -error;
            }
            const Vec3 imaginary = error.GetXYZ();
            const float sine_half = imaginary.Length();
            const Vec3 local_angle = sine_half > 1.0e-6f
                ? imaginary * (2.0f * std::atan2(sine_half, error.GetW()) / sine_half)
                : Vec3::sZero();
            world_error = rotation_a * local_angle;
        }

        const Mat44 inverse_inertia_a = dynamic_a ? bodies.GetInverseInertia(record.body_a) : Mat44::sZero();
        const Mat44 inverse_inertia_b = dynamic_b ? bodies.GetInverseInertia(record.body_b) : Mat44::sZero();
        Vec3 angular_impulse = Vec3::sZero();

        if (drive.mode == 1 && world_error.LengthSq() > 1.0e-8f)
        {
            const Vec3 direction = world_error.Normalized();
            float inverse_effective = 0.0f;
            if (dynamic_a)
            {
                inverse_effective += EffectiveInverseInertia(direction, inverse_inertia_a);
            }
            if (dynamic_b)
            {
                inverse_effective += EffectiveInverseInertia(direction, inverse_inertia_b);
            }
            if (inverse_effective > 1.0e-9f)
            {
                const float kp = std::min(drive.stiffness * inverse_effective,
                    max_stiffness_stability * inverse_dt_squared);
                angular_impulse += world_error * (kp * delta_time / inverse_effective);
            }
        }

        if (relative_angular_velocity.LengthSq() > 1.0e-8f)
        {
            const Vec3 direction = relative_angular_velocity.Normalized();
            float inverse_effective = 0.0f;
            if (dynamic_a)
            {
                inverse_effective += EffectiveInverseInertia(direction, inverse_inertia_a);
            }
            if (dynamic_b)
            {
                inverse_effective += EffectiveInverseInertia(direction, inverse_inertia_b);
            }
            if (inverse_effective > 1.0e-9f)
            {
                const float kd = std::min(drive.damping * inverse_effective,
                    max_damping_stability * inverse_dt);
                angular_impulse -= relative_angular_velocity * (kd * delta_time / inverse_effective);
            }
        }

        const float max_impulse = drive.max_torque * delta_time;
        const float length_squared = angular_impulse.LengthSq();
        if (length_squared > max_impulse * max_impulse)
        {
            angular_impulse *= max_impulse / std::sqrt(length_squared);
        }
        if (angular_impulse.LengthSq() <= 1.0e-12f)
        {
            continue;
        }
        if (dynamic_b)
        {
            bodies.ActivateBody(record.body_b);
            bodies.AddAngularImpulse(record.body_b, angular_impulse);
        }
        if (dynamic_a)
        {
            bodies.ActivateBody(record.body_a);
            bodies.AddAngularImpulse(record.body_a, -angular_impulse);
        }
    }
}

}

extern "C" {

aibou_jolt_world* aibou_jolt_world_create(const aibou_jolt_vec3* gravity)
{
    const aibou_jolt_vec3 world_gravity = gravity == nullptr
        ? aibou_jolt_vec3{ 0.0f, -9.81f, 0.0f } : *gravity;
    return new aibou_jolt_world(world_gravity);
}

void aibou_jolt_world_destroy(aibou_jolt_world* world)
{
    delete world;
}

void aibou_jolt_world_set_gravity(aibou_jolt_world* world, aibou_jolt_vec3 gravity)
{
    if (world != nullptr)
    {
        world->physics.SetGravity(ToJolt(gravity));
    }
}

aibou_jolt_vec3 aibou_jolt_world_get_gravity(const aibou_jolt_world* world)
{
    return world == nullptr ? aibou_jolt_vec3{} : FromJolt(world->physics.GetGravity());
}

uint32_t aibou_jolt_world_get_body_count(const aibou_jolt_world* world)
{
    return world == nullptr ? 0 : uint32_t(world->bodies.size());
}

uint32_t aibou_jolt_world_get_active_body_count(const aibou_jolt_world* world)
{
    return world == nullptr ? 0 : world->physics.GetNumActiveBodies(EBodyType::RigidBody);
}

uint32_t aibou_jolt_world_get_active_soft_body_count(const aibou_jolt_world* world)
{
    return world == nullptr ? 0 : world->physics.GetNumActiveBodies(EBodyType::SoftBody);
}

uint32_t aibou_jolt_world_get_constraint_count(const aibou_jolt_world* world)
{
    return world == nullptr ? 0 : uint32_t(world->constraints.size());
}

void aibou_jolt_world_set_layer_collision(aibou_jolt_world* world, uint8_t layer_a,
    uint8_t layer_b, uint8_t enabled)
{
    if (world != nullptr && layer_a < kLayerCount && layer_b < kLayerCount)
    {
        world->pairs.Set(layer_a, layer_b, enabled != 0);
    }
}

void aibou_jolt_world_ignore_collision(aibou_jolt_world* world, uint64_t handle_a,
    uint64_t handle_b, uint8_t ignore)
{
    if (world == nullptr)
    {
        return;
    }
    const BodyID id_a = world->GetBodyId(handle_a);
    const BodyID id_b = world->GetBodyId(handle_b);
    if (id_a.IsInvalid() || id_b.IsInvalid())
    {
        return;
    }
    std::lock_guard<std::mutex> lock(world->ignored_mutex);
    const uint64_t key = MakePairKey(id_a.GetIndexAndSequenceNumber(), id_b.GetIndexAndSequenceNumber());
    if (ignore != 0)
    {
        world->ignored_pairs.insert(key);
    }
    else
    {
        world->ignored_pairs.erase(key);
    }
}

void aibou_jolt_world_step(aibou_jolt_world* world, float delta_time_seconds)
{
    if (world != nullptr && delta_time_seconds > 0.0f)
    {
        ApplyJointDrives(*world, delta_time_seconds);
        world->physics.Update(delta_time_seconds, 1, &world->temp_allocator, &world->jobs);
    }
}

void aibou_jolt_world_shift_origin(aibou_jolt_world* world, aibou_jolt_vec3 delta)
{
    if (world == nullptr || (delta.x == 0.0f && delta.y == 0.0f && delta.z == 0.0f))
    {
        return;
    }
    BodyInterface& body_interface = world->physics.GetBodyInterface();
    const Vec3 shift = ToJolt(delta);
    for (const auto& entry : world->bodies)
    {
        const BodyID id = entry.second.id;
        const RVec3 position = body_interface.GetPosition(id);
        body_interface.SetPosition(id, position + shift, EActivation::DontActivate);
    }
    for (auto& entry : world->characters)
    {
        CharacterVirtual& character = *entry.second.character;
        character.SetPosition(character.GetPosition() + shift);
        const BodyID inner = character.GetInnerBodyID();
        if (!inner.IsInvalid())
        {
            const RVec3 inner_position = body_interface.GetPosition(inner);
            body_interface.SetPosition(inner, inner_position + shift, EActivation::DontActivate);
        }
    }
}

size_t aibou_jolt_world_read_body_states(aibou_jolt_world* world, const uint64_t* handles,
    size_t count, aibou_jolt_body_state* states)
{
    if (world == nullptr || handles == nullptr || states == nullptr)
    {
        return 0;
    }
    BodyInterface& bodies = world->physics.GetBodyInterface();
    for (size_t i = 0; i < count; ++i)
    {
        const auto found = world->bodies.find(handles[i]);
        if (found == world->bodies.end())
        {
            states[i] = {};
            continue;
        }
        const BodyID id = found->second.id;
        states[i] = {
            FromJolt(Vec3(bodies.GetPosition(id))),
            FromJolt(bodies.GetRotation(id)),
            FromJolt(bodies.GetLinearVelocity(id)),
            FromJolt(bodies.GetAngularVelocity(id)),
            uint8_t(bodies.IsActive(id) ? 1 : 0),
            {}
        };
    }
    return count;
}

size_t aibou_jolt_world_read_dynamic_transforms(aibou_jolt_world* world,
    aibou_jolt_transform* transforms, size_t capacity)
{
    if (world == nullptr || (transforms == nullptr && capacity != 0))
    {
        return 0;
    }
    const BodyInterface& bodies = world->physics.GetBodyInterface();
    size_t written = 0;
    for (const auto& entry : world->bodies)
    {
        const BodyID id = entry.second.id;
        if (entry.second.is_soft_body ||
            bodies.GetMotionType(id) != EMotionType::Dynamic ||
            !bodies.IsActive(id))
        {
            continue;
        }
        if (written == capacity)
        {
            break;
        }
        transforms[written++] = {
            entry.first,
            FromJolt(Vec3(bodies.GetPosition(id))),
            FromJolt(bodies.GetRotation(id))
        };
    }
    return written;
}

size_t aibou_jolt_world_write_body_states(aibou_jolt_world* world, const uint64_t* handles,
    size_t count, const aibou_jolt_body_state* states)
{
    if (world == nullptr || handles == nullptr || states == nullptr)
    {
        return 0;
    }
    BodyInterface& bodies = world->physics.GetBodyInterface();
    for (size_t i = 0; i < count; ++i)
    {
        const auto found = world->bodies.find(handles[i]);
        if (found == world->bodies.end())
        {
            continue;
        }
        const BodyID id = found->second.id;
        const aibou_jolt_body_state& state = states[i];
        const Quat rotation = ToJolt(state.rotation).LengthSq() > 1.0e-6f
            ? ToJolt(state.rotation).Normalized() : Quat::sIdentity();
        const EActivation activation = state.awake != 0 ? EActivation::Activate : EActivation::DontActivate;
        bodies.SetPositionAndRotation(id, ToJolt(state.position), rotation, activation);
        bodies.SetLinearVelocity(id, ToJolt(state.linear_velocity));
        bodies.SetAngularVelocity(id, ToJolt(state.angular_velocity));
        if (state.awake == 0)
        {
            bodies.DeactivateBody(id);
        }
    }
    return count;
}

uint64_t aibou_jolt_world_create_body(aibou_jolt_world* world, const aibou_jolt_body_desc* desc)
{
    if (world == nullptr || desc == nullptr || desc->layer >= kLayerCount)
    {
        return 0;
    }
    Ref<Shape> shape = CreateShape(*desc);
    BodyCreationSettings settings = MakeBodySettings(*desc, shape);
    Body* body = world->physics.GetBodyInterface().CreateBody(settings);
    return AddBody(*world, body, RefConst<Shape>(shape), false);
}

uint64_t aibou_jolt_world_create_triangle_mesh_body(aibou_jolt_world* world,
    const aibou_jolt_vec3* vertices, size_t vertex_count, const uint32_t* indices,
    size_t index_count, aibou_jolt_vec3 position, aibou_jolt_quat rotation,
    float friction, float restitution, uint8_t layer, uint64_t user_data)
{
    if (world == nullptr || vertices == nullptr || indices == nullptr || vertex_count == 0 ||
        index_count < 3 || index_count % 3 != 0 || layer >= kLayerCount)
    {
        return 0;
    }
    MeshShapeSettings settings;
    for (size_t i = 0; i < vertex_count; ++i)
    {
        const aibou_jolt_vec3 vertex = vertices[i];
        settings.mTriangleVertices.emplace_back(vertex.x, vertex.y, vertex.z);
    }
    for (size_t i = 0; i < index_count; i += 3)
    {
        if (indices[i] >= vertex_count || indices[i + 1] >= vertex_count || indices[i + 2] >= vertex_count)
        {
            return 0;
        }
        settings.mIndexedTriangles.emplace_back(indices[i], indices[i + 1], indices[i + 2], 0, 0);
    }
    Shape::ShapeResult result = settings.Create();
    if (result.HasError())
    {
        return 0;
    }
    Ref<Shape> shape = result.Get();
    aibou_jolt_body_desc desc{};
    desc.motion_type = 0;
    desc.position = position;
    desc.rotation = rotation;
    desc.friction = friction;
    desc.restitution = restitution;
    desc.layer = layer;
    desc.user_data = user_data;
    BodyCreationSettings creation = MakeBodySettings(desc, shape);
    Body* body = world->physics.GetBodyInterface().CreateBody(creation);
    return AddBody(*world, body, RefConst<Shape>(shape), false);
}

uint64_t aibou_jolt_world_create_convex_hull_body(aibou_jolt_world* world,
    const aibou_jolt_vec3* points, size_t point_count, uint32_t motion_type,
    aibou_jolt_vec3 position, aibou_jolt_quat rotation, float friction,
    float restitution, uint8_t layer, uint64_t user_data)
{
    if (world == nullptr || points == nullptr || point_count < 4 || layer >= kLayerCount)
    {
        return 0;
    }
    Array<Vec3> jolt_points;
    for (size_t i = 0; i < point_count; ++i)
    {
        jolt_points.push_back(ToJolt(points[i]));
    }
    ConvexHullShapeSettings settings(jolt_points, 0.05f);
    Shape::ShapeResult result = settings.Create();
    if (result.HasError())
    {
        return 0;
    }
    Ref<Shape> shape = result.Get();
    aibou_jolt_body_desc desc{};
    desc.motion_type = motion_type;
    desc.position = position;
    desc.rotation = rotation;
    desc.friction = friction;
    desc.restitution = restitution;
    desc.layer = layer;
    desc.user_data = user_data;
    BodyCreationSettings creation = MakeBodySettings(desc, shape);
    Body* body = world->physics.GetBodyInterface().CreateBody(creation);
    const bool activate = motion_type != 0;
    const uint64_t handle = AddBody(*world, body, RefConst<Shape>(shape), false);
    if (!activate && handle != 0)
    {
        world->physics.GetBodyInterface().DeactivateBody(world->bodies.at(handle).id);
    }
    return handle;
}

uint64_t aibou_jolt_world_create_cloth(aibou_jolt_world* world,
    const aibou_jolt_cloth_desc* desc)
{
    if (world == nullptr || desc == nullptr)
    {
        return 0;
    }
    const int width = std::max(2, desc->grid_width);
    const int height = std::max(2, desc->grid_height);
    const float half_width = float(width - 1) * desc->spacing * 0.5f;
    const float half_height = float(height - 1) * desc->spacing * 0.5f;
    Ref<SoftBodySharedSettings> shared = new SoftBodySharedSettings();
    for (int y = 0; y < height; ++y)
    {
        for (int x = 0; x < width; ++x)
        {
            const bool pinned = desc->pin_top_corners != 0 && y == 0 && (x == 0 || x == width - 1);
            shared->mVertices.emplace_back(
                Float3(float(x) * desc->spacing - half_width, 0.0f,
                    float(y) * desc->spacing - half_height),
                Float3(0.0f, 0.0f, 0.0f), pinned ? 0.0f : 1.0f);
        }
    }
    for (int y = 0; y < height - 1; ++y)
    {
        for (int x = 0; x < width - 1; ++x)
        {
            const uint32_t i00 = uint32_t(y * width + x);
            const uint32_t i10 = i00 + 1;
            const uint32_t i01 = uint32_t((y + 1) * width + x);
            const uint32_t i11 = i01 + 1;
            shared->mFaces.emplace_back(i00, i01, i11, 0);
            shared->mFaces.emplace_back(i00, i11, i10, 0);
        }
    }
    std::vector<SoftBodySharedSettings::VertexAttributes> attributes(
        shared->mVertices.size(),
        SoftBodySharedSettings::VertexAttributes(desc->compliance, 0.0f, FLT_MAX));
    shared->CreateConstraints(attributes.data(), uint32_t(attributes.size()),
        SoftBodySharedSettings::EBendType::Distance);
    shared->Optimize();

    SoftBodyCreationSettings creation(shared, ToJolt(desc->position), Quat::sIdentity(), ObjectLayer(1));
    creation.mNumIterations = desc->solver_iterations;
    creation.mFriction = desc->friction;
    creation.mRestitution = desc->restitution;
    Body* body = world->physics.GetBodyInterface().CreateSoftBody(creation);
    const uint64_t handle = AddBody(*world, body, {}, true);
    if (handle != 0)
    {
        world->physics.GetBodyInterface().ActivateBody(world->bodies.at(handle).id);
    }
    return handle;
}

void aibou_jolt_world_destroy_body(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return;
    }
    const auto found = world->bodies.find(handle);
    if (found == world->bodies.end())
    {
        return;
    }
    const BodyID id = found->second.id;
    RemoveConstraintsForBody(*world, handle);
    world->EmitRemovedForBody(id.GetIndexAndSequenceNumber());
    {
        std::lock_guard<std::mutex> lock(world->ignored_mutex);
        for (auto it = world->ignored_pairs.begin(); it != world->ignored_pairs.end();)
        {
            const uint32_t first = uint32_t(*it >> 32);
            const uint32_t second = uint32_t(*it);
            if (first == id.GetIndexAndSequenceNumber() || second == id.GetIndexAndSequenceNumber())
            {
                it = world->ignored_pairs.erase(it);
            }
            else
            {
                ++it;
            }
        }
    }
    {
        std::lock_guard<std::mutex> lock(world->body_mutex);
        world->ids_to_handles.erase(id.GetIndexAndSequenceNumber());
    }
    world->handles_to_ids.erase(handle);
    world->physics.GetBodyInterface().RemoveBody(id);
    world->physics.GetBodyInterface().DestroyBody(id);
    world->bodies.erase(found);
}

uint8_t aibou_jolt_world_is_awake(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return 0;
    }
    const BodyID id = world->GetBodyId(handle);
    return !id.IsInvalid() && world->physics.GetBodyInterface().IsActive(id) ? 1 : 0;
}

aibou_jolt_vec3 aibou_jolt_world_get_position(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const BodyID id = world->GetBodyId(handle);
    return id.IsInvalid() ? aibou_jolt_vec3{} :
        FromJolt(Vec3(world->physics.GetBodyInterface().GetPosition(id)));
}

aibou_jolt_quat aibou_jolt_world_get_rotation(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const BodyID id = world->GetBodyId(handle);
    return id.IsInvalid() ? aibou_jolt_quat{} :
        FromJolt(world->physics.GetBodyInterface().GetRotation(id));
}

void aibou_jolt_world_set_position_rotation(aibou_jolt_world* world, uint64_t handle,
    aibou_jolt_vec3 position, aibou_jolt_quat rotation)
{
    if (world == nullptr)
    {
        return;
    }
    const BodyID id = world->GetBodyId(handle);
    if (!id.IsInvalid())
    {
        world->physics.GetBodyInterface().SetPositionAndRotation(id, ToJolt(position),
            ToJolt(rotation), EActivation::Activate);
    }
}

aibou_jolt_vec3 aibou_jolt_world_get_linear_velocity(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const BodyID id = world->GetBodyId(handle);
    return id.IsInvalid() ? aibou_jolt_vec3{} :
        FromJolt(world->physics.GetBodyInterface().GetLinearVelocity(id));
}

void aibou_jolt_world_set_linear_velocity(aibou_jolt_world* world, uint64_t handle,
    aibou_jolt_vec3 velocity)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().SetLinearVelocity(id, ToJolt(velocity));
        }
    }
}

aibou_jolt_vec3 aibou_jolt_world_get_angular_velocity(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const BodyID id = world->GetBodyId(handle);
    return id.IsInvalid() ? aibou_jolt_vec3{} :
        FromJolt(world->physics.GetBodyInterface().GetAngularVelocity(id));
}

void aibou_jolt_world_set_angular_velocity(aibou_jolt_world* world, uint64_t handle,
    aibou_jolt_vec3 velocity)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().SetAngularVelocity(id, ToJolt(velocity));
        }
    }
}

void aibou_jolt_world_move_kinematic(aibou_jolt_world* world, uint64_t handle,
    aibou_jolt_vec3 position, aibou_jolt_quat rotation, float delta_time_seconds)
{
    if (world != nullptr && delta_time_seconds > 0.0f)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().MoveKinematic(id, ToJolt(position),
                ToJolt(rotation), delta_time_seconds);
        }
    }
}

void aibou_jolt_world_set_gravity_factor(aibou_jolt_world* world, uint64_t handle, float factor)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().SetGravityFactor(id, factor);
        }
    }
}

void aibou_jolt_world_activate_body(aibou_jolt_world* world, uint64_t handle)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().ActivateBody(id);
        }
    }
}

void aibou_jolt_world_deactivate_body(aibou_jolt_world* world, uint64_t handle)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().DeactivateBody(id);
        }
    }
}

uint64_t aibou_jolt_world_get_user_data(aibou_jolt_world* world, uint64_t handle)
{
    if (world == nullptr)
    {
        return 0;
    }
    const BodyID id = world->GetBodyId(handle);
    return id.IsInvalid() ? 0 : world->physics.GetBodyInterface().GetUserData(id);
}

void aibou_jolt_world_add_force(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 force)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().AddForce(id, ToJolt(force));
        }
    }
}

void aibou_jolt_world_add_impulse(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 impulse)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().AddImpulse(id, ToJolt(impulse));
        }
    }
}

void aibou_jolt_world_add_angular_impulse(aibou_jolt_world* world, uint64_t handle,
    aibou_jolt_vec3 impulse)
{
    if (world != nullptr)
    {
        const BodyID id = world->GetBodyId(handle);
        if (!id.IsInvalid())
        {
            world->physics.GetBodyInterface().AddAngularImpulse(id, ToJolt(impulse));
        }
    }
}

uint64_t aibou_jolt_world_create_character(aibou_jolt_world* world,
    const aibou_jolt_character_desc* desc, uint64_t* inner_body_handle)
{
    if (world == nullptr || desc == nullptr || desc->layer >= kLayerCount ||
        desc->inner_body_layer >= kLayerCount)
    {
        return 0;
    }
    Ref<Shape> standing_shape = new CapsuleShape(desc->half_height, desc->radius);
    Ref<Shape> inner_shape = new CapsuleShape(desc->half_height, desc->radius);
    Vec3 up = ToJolt(desc->up);
    up = up.LengthSq() > 1.0e-6f ? up.Normalized() : Vec3::sAxisY();
    CharacterVirtualSettings settings;
    settings.mShape = standing_shape;
    settings.mInnerBodyShape = inner_shape;
    settings.mInnerBodyLayer = ObjectLayer(uint32_t(desc->inner_body_layer) * 2 + 1);
    settings.mMass = desc->mass;
    settings.mMaxStrength = desc->max_strength;
    settings.mMaxSlopeAngle = desc->max_slope_angle;
    settings.mUp = up;
    settings.mSupportingVolume = Plane(up, -desc->radius);
    const uint64_t character_handle = world->next_character_handle++;
    auto character = std::make_unique<CharacterVirtual>(&settings, ToJolt(desc->position),
        Quat::sIdentity(), desc->user_data, &world->physics);
    const BodyID inner_id = character->GetInnerBodyID();
    uint64_t inner_handle = 0;
    if (!inner_id.IsInvalid())
    {
        inner_handle = world->next_body_handle++;
        world->handles_to_ids.emplace(inner_handle, inner_id);
        world->physics.GetBodyInterface().SetUserData(inner_id, desc->user_data);
        std::lock_guard<std::mutex> lock(world->body_mutex);
        world->ids_to_handles.emplace(inner_id.GetIndexAndSequenceNumber(), inner_handle);
    }
    if (inner_body_handle != nullptr)
    {
        *inner_body_handle = inner_handle;
    }
    CharacterRecord record;
    record.character = std::move(character);
    record.standing_shape = std::move(standing_shape);
    record.inner_shape = std::move(inner_shape);
    record.step_height = desc->step_height;
    record.object_layer = ObjectLayer(uint32_t(desc->layer) * 2 + 1);
    record.inner_handle = inner_handle;
    world->characters.emplace(character_handle, std::move(record));
    return character_handle;
}

void aibou_jolt_world_update_character(aibou_jolt_world* world, uint64_t character_handle,
    float delta_time_seconds, aibou_jolt_vec3 desired_velocity)
{
    if (world == nullptr || delta_time_seconds <= 0.0f)
    {
        return;
    }
    const auto found = world->characters.find(character_handle);
    if (found == world->characters.end())
    {
        return;
    }
    CharacterRecord& record = found->second;
    CharacterVirtual& character = *record.character;
    character.UpdateGroundVelocity();
    const Vec3 up = character.GetUp();
    const Vec3 current_velocity = character.GetLinearVelocity();
    const Vec3 ground_velocity = character.GetGroundVelocity();
    const Vec3 desired = ToJolt(desired_velocity);
    const float desired_up_speed = desired.Dot(up);
    const Vec3 desired_horizontal = desired - up * desired_up_speed;
    Vec3 velocity;
    switch (character.GetGroundState())
    {
    case CharacterBase::EGroundState::OnGround:
        velocity = ground_velocity + desired_horizontal;
        if (desired_up_speed > 0.0f)
        {
            velocity += up * desired_up_speed;
        }
        break;
    default:
    {
        const float current_up_speed = current_velocity.Dot(up);
        velocity = desired_horizontal + up * current_up_speed + world->physics.GetGravity() * delta_time_seconds;
        if (character.GetGroundState() == CharacterBase::EGroundState::OnSteepGround)
        {
            velocity = character.CancelVelocityTowardsSteepSlopes(velocity);
        }
        break;
    }
    }
    character.SetLinearVelocity(velocity);
    CharacterVirtual::ExtendedUpdateSettings settings;
    settings.mStickToFloorStepDown = -up * std::max(0.5f, record.step_height);
    settings.mWalkStairsStepUp = up * record.step_height;
    settings.mWalkStairsMinStepForward = 0.02f;
    settings.mWalkStairsStepForwardTest = 0.15f;
    settings.mWalkStairsCosAngleForwardContact = std::cos(DegreesToRadians(75.0f));
    ExcludingBodyFilter body_filter(*world, character.GetInnerBodyID());
    auto broad_filter = world->physics.GetDefaultBroadPhaseLayerFilter(record.object_layer);
    auto object_filter = world->physics.GetDefaultLayerFilter(record.object_layer);
    const ShapeFilter shape_filter;
    character.ExtendedUpdate(delta_time_seconds, world->physics.GetGravity(), settings,
        broad_filter, object_filter, body_filter, shape_filter, world->temp_allocator);
}

aibou_jolt_vec3 aibou_jolt_world_get_character_position(aibou_jolt_world* world,
    uint64_t character_handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const auto found = world->characters.find(character_handle);
    return found == world->characters.end() ? aibou_jolt_vec3{} :
        FromJolt(Vec3(found->second.character->GetPosition()));
}

void aibou_jolt_world_set_character_position(aibou_jolt_world* world,
    uint64_t character_handle, aibou_jolt_vec3 position)
{
    if (world != nullptr)
    {
        const auto found = world->characters.find(character_handle);
        if (found != world->characters.end())
        {
            found->second.character->SetPosition(ToJolt(position));
        }
    }
}

aibou_jolt_vec3 aibou_jolt_world_get_character_velocity(aibou_jolt_world* world,
    uint64_t character_handle)
{
    if (world == nullptr)
    {
        return {};
    }
    const auto found = world->characters.find(character_handle);
    return found == world->characters.end() ? aibou_jolt_vec3{} :
        FromJolt(found->second.character->GetLinearVelocity());
}

void aibou_jolt_world_set_character_velocity(aibou_jolt_world* world,
    uint64_t character_handle, aibou_jolt_vec3 velocity)
{
    if (world != nullptr)
    {
        const auto found = world->characters.find(character_handle);
        if (found != world->characters.end())
        {
            found->second.character->SetLinearVelocity(ToJolt(velocity));
        }
    }
}

uint32_t aibou_jolt_world_get_character_ground_state(aibou_jolt_world* world,
    uint64_t character_handle)
{
    if (world == nullptr)
    {
        return AIBOU_JOLT_GROUND_IN_AIR;
    }
    const auto found = world->characters.find(character_handle);
    if (found == world->characters.end())
    {
        return AIBOU_JOLT_GROUND_IN_AIR;
    }
    switch (found->second.character->GetGroundState())
    {
    case CharacterBase::EGroundState::OnGround: return AIBOU_JOLT_GROUND_ON_GROUND;
    case CharacterBase::EGroundState::OnSteepGround: return AIBOU_JOLT_GROUND_ON_STEEP_GROUND;
    case CharacterBase::EGroundState::NotSupported: return AIBOU_JOLT_GROUND_NOT_SUPPORTED;
    default: return AIBOU_JOLT_GROUND_IN_AIR;
    }
}

void aibou_jolt_world_set_character_up(aibou_jolt_world* world,
    uint64_t character_handle, aibou_jolt_vec3 up)
{
    if (world != nullptr)
    {
        const auto found = world->characters.find(character_handle);
        if (found != world->characters.end())
        {
            Vec3 direction = ToJolt(up);
            if (direction.LengthSq() > 1.0e-6f)
            {
                found->second.character->SetUp(direction.Normalized());
            }
        }
    }
}

uint64_t aibou_jolt_world_get_character_inner_body(aibou_jolt_world* world,
    uint64_t character_handle)
{
    if (world == nullptr)
    {
        return 0;
    }
    const auto found = world->characters.find(character_handle);
    return found == world->characters.end() ? 0 : found->second.inner_handle;
}

void aibou_jolt_world_destroy_character(aibou_jolt_world* world, uint64_t character_handle)
{
    if (world == nullptr)
    {
        return;
    }
    const auto found = world->characters.find(character_handle);
    if (found == world->characters.end())
    {
        return;
    }
    const BodyID inner = found->second.character->GetInnerBodyID();
    if (!inner.IsInvalid())
    {
        world->EmitRemovedForBody(inner.GetIndexAndSequenceNumber());
        {
            std::lock_guard<std::mutex> lock(world->body_mutex);
            world->ids_to_handles.erase(inner.GetIndexAndSequenceNumber());
        }
        {
            std::lock_guard<std::mutex> lock(world->ignored_mutex);
            for (auto it = world->ignored_pairs.begin(); it != world->ignored_pairs.end();)
            {
                const uint32_t first = uint32_t(*it >> 32);
                const uint32_t second = uint32_t(*it);
                if (first == inner.GetIndexAndSequenceNumber() || second == inner.GetIndexAndSequenceNumber())
                {
                    it = world->ignored_pairs.erase(it);
                }
                else
                {
                    ++it;
                }
            }
        }
        world->handles_to_ids.erase(found->second.inner_handle);
    }
    world->characters.erase(found);
}

uint64_t aibou_jolt_world_create_constraint(aibou_jolt_world* world, uint32_t type,
    uint64_t handle_a, uint64_t handle_b, const float* values)
{
    if (world == nullptr || values == nullptr)
    {
        return 0;
    }
    const auto found_a = world->bodies.find(handle_a);
    const auto found_b = world->bodies.find(handle_b);
    if (found_a == world->bodies.end() || found_b == world->bodies.end())
    {
        return 0;
    }
    Body* body_a = world->physics.GetBodyLockInterfaceNoLock().TryGetBody(found_a->second.id);
    Body* body_b = world->physics.GetBodyLockInterfaceNoLock().TryGetBody(found_b->second.id);
    if (body_a == nullptr || body_b == nullptr)
    {
        return 0;
    }

    TwoBodyConstraint* constraint = nullptr;
    if (type == 0)
    {
        DistanceConstraintSettings settings;
        settings.mSpace = EConstraintSpace::WorldSpace;
        settings.mPoint1 = RVec3(values[0], values[1], values[2]);
        settings.mPoint2 = RVec3(values[3], values[4], values[5]);
        settings.mMinDistance = values[6];
        settings.mMaxDistance = values[7];
        constraint = settings.Create(*body_a, *body_b);
    }
    else if (type == 1)
    {
        Vec3 axis(values[3], values[4], values[5]);
        if (axis.LengthSq() < 1.0e-6f)
        {
            return 0;
        }
        axis = axis.Normalized();
        const Vec3 reference = std::abs(axis.Dot(Vec3::sAxisY())) < 0.9f
            ? Vec3::sAxisY() : Vec3::sAxisX();
        const Vec3 normal = axis.Cross(reference).Normalized();
        HingeConstraintSettings settings;
        settings.mSpace = EConstraintSpace::WorldSpace;
        settings.mPoint1 = RVec3(values[0], values[1], values[2]);
        settings.mPoint2 = settings.mPoint1;
        settings.mHingeAxis1 = settings.mHingeAxis2 = axis;
        settings.mNormalAxis1 = settings.mNormalAxis2 = normal;
        settings.mLimitsMin = values[6];
        settings.mLimitsMax = values[7];
        settings.mMaxFrictionTorque = values[8];
        constraint = settings.Create(*body_a, *body_b);
    }
    else if (type == 2)
    {
        PointConstraintSettings settings;
        settings.mSpace = EConstraintSpace::WorldSpace;
        settings.mPoint1 = settings.mPoint2 = RVec3(values[0], values[1], values[2]);
        constraint = settings.Create(*body_a, *body_b);
    }
    else if (type == 3)
    {
        Vec3 twist(values[3], values[4], values[5]);
        if (twist.LengthSq() < 1.0e-6f)
        {
            return 0;
        }
        twist = twist.Normalized();
        const Vec3 reference = std::abs(twist.Dot(Vec3::sAxisX())) < 0.9f
            ? Vec3::sAxisX() : Vec3::sAxisY();
        const Vec3 plane = twist.Cross(reference).Normalized();
        SwingTwistConstraintSettings settings;
        settings.mSpace = EConstraintSpace::WorldSpace;
        settings.mPosition1 = settings.mPosition2 = RVec3(values[0], values[1], values[2]);
        settings.mTwistAxis1 = settings.mTwistAxis2 = twist;
        settings.mPlaneAxis1 = settings.mPlaneAxis2 = plane;
        settings.mNormalHalfConeAngle = values[6];
        settings.mPlaneHalfConeAngle = values[7];
        settings.mTwistMinAngle = values[8];
        settings.mTwistMaxAngle = values[9];
        constraint = settings.Create(*body_a, *body_b);
    }
    if (constraint == nullptr)
    {
        return 0;
    }
    const uint64_t handle = world->next_constraint_handle++;
    Ref<TwoBodyConstraint> owned_constraint(constraint);
    world->physics.AddConstraint(constraint);
    world->constraints.emplace(handle,
        ConstraintRecord{ std::move(owned_constraint), found_a->second.id, found_b->second.id, {} });
    return handle;
}

void aibou_jolt_world_set_joint_drive(aibou_jolt_world* world, uint64_t handle,
    const aibou_jolt_joint_drive* drive)
{
    if (world == nullptr || drive == nullptr)
    {
        return;
    }
    const auto found = world->constraints.find(handle);
    if (found != world->constraints.end())
    {
        found->second.drive = *drive;
    }
}

void aibou_jolt_world_destroy_constraint(aibou_jolt_world* world, uint64_t handle)
{
    if (world != nullptr)
    {
        RemoveConstraint(*world, handle);
    }
}

uint8_t aibou_jolt_world_try_raycast(aibou_jolt_world* world, aibou_jolt_vec3 origin,
    aibou_jolt_vec3 direction, float max_distance, uint32_t layer_mask, uint64_t ignore0,
    uint64_t ignore1, uint8_t include_sensors, aibou_jolt_raycast_hit* hit)
{
    if (world == nullptr || hit == nullptr || max_distance <= 0.0f)
    {
        return 0;
    }
    Vec3 ray_direction = ToJolt(direction);
    if (ray_direction.LengthSq() < 1.0e-12f)
    {
        return 0;
    }
    ray_direction = ray_direction.Normalized() * max_distance;
    const RRayCast ray(ToJolt(origin), ray_direction);
    RayCastResult result;
    const BodyID ignored_a = world->GetBodyId(ignore0);
    const BodyID ignored_b = world->GetBodyId(ignore1);
    RayLayerFilter layer_filter(layer_mask);
    RayBodyFilter body_filter(ignored_a, ignored_b, include_sensors != 0);
    if (!world->physics.GetNarrowPhaseQuery().CastRay(ray, result, {}, layer_filter, body_filter))
    {
        return 0;
    }
    const Vec3 point = ToJolt(origin) + ray_direction * result.mFraction;
    Vec3 normal = Vec3::sAxisY();
    uint64_t user_data = 0;
    BodyLockRead body_lock(world->physics.GetBodyLockInterface(), result.mBodyID);
    if (body_lock.Succeeded())
    {
        const Body& body = body_lock.GetBody();
        normal = body.GetWorldSpaceSurfaceNormal(result.mSubShapeID2, RVec3(point));
        user_data = body.GetUserData();
    }
    hit->body = world->GetHandle(result.mBodyID.GetIndexAndSequenceNumber());
    hit->point = FromJolt(point);
    hit->normal = FromJolt(normal);
    hit->fraction = result.mFraction;
    hit->user_data = user_data;
    return 1;
}

uint8_t aibou_jolt_world_try_dequeue_contact(aibou_jolt_world* world,
    aibou_jolt_contact_event* contact)
{
    if (world == nullptr || contact == nullptr)
    {
        return 0;
    }
    std::lock_guard<std::mutex> lock(world->contact_mutex);
    if (world->event_count == 0)
    {
        return 0;
    }
    *contact = world->events[world->event_head];
    world->event_head = (world->event_head + 1) % kEventCapacity;
    --world->event_count;
    return 1;
}

uint64_t aibou_jolt_world_get_dropped_contact_count(const aibou_jolt_world* world)
{
    return world == nullptr ? 0 : world->dropped_contacts.load(std::memory_order_relaxed);
}

void aibou_jolt_world_drain_contacts(aibou_jolt_world* world)
{
    if (world != nullptr)
    {
        std::lock_guard<std::mutex> lock(world->contact_mutex);
        world->event_head = 0;
        world->event_count = 0;
    }
}

}
