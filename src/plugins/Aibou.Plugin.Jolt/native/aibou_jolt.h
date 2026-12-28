#pragma once

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#if defined(AIBOU_JOLT_BUILD)
#define AIBOU_JOLT_API __declspec(dllexport)
#else
#define AIBOU_JOLT_API __declspec(dllimport)
#endif
#else
#define AIBOU_JOLT_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct aibou_jolt_world aibou_jolt_world;

typedef struct aibou_jolt_vec3 {
    float x, y, z;
} aibou_jolt_vec3;

typedef struct aibou_jolt_quat {
    float x, y, z, w;
} aibou_jolt_quat;

typedef struct aibou_jolt_body_state {
    aibou_jolt_vec3 position;
    aibou_jolt_quat rotation;
    aibou_jolt_vec3 linear_velocity;
    aibou_jolt_vec3 angular_velocity;
    uint8_t awake;
    uint8_t reserved[7];
} aibou_jolt_body_state;

typedef struct aibou_jolt_transform {
    uint64_t handle;
    aibou_jolt_vec3 position;
    aibou_jolt_quat rotation;
} aibou_jolt_transform;

typedef struct aibou_jolt_contact_event {
    uint64_t body_a;
    uint64_t body_b;
    uint32_t type;
    aibou_jolt_vec3 normal;
    float penetration_depth;
    uint8_t is_sensor;
    uint8_t reserved[3];
} aibou_jolt_contact_event;

typedef struct aibou_jolt_raycast_hit {
    uint64_t body;
    aibou_jolt_vec3 point;
    aibou_jolt_vec3 normal;
    float fraction;
    uint64_t user_data;
} aibou_jolt_raycast_hit;

typedef struct aibou_jolt_body_desc {
    uint32_t shape_kind; /* 0 box, 1 sphere, 2 capsule */
    uint32_t motion_type; /* 0 static, 1 kinematic, 2 dynamic */
    aibou_jolt_vec3 half_extents;
    float radius;
    float half_height;
    aibou_jolt_vec3 position;
    aibou_jolt_quat rotation;
    float restitution;
    float friction;
    uint8_t is_sensor;
    uint8_t use_ccd;
    uint8_t layer;
    uint8_t reserved;
    uint64_t user_data;
    float gravity_factor;
    float mass;
} aibou_jolt_body_desc;

typedef struct aibou_jolt_character_desc {
    float radius;
    float half_height;
    aibou_jolt_vec3 position;
    float max_slope_angle;
    float step_height;
    float mass;
    float max_strength;
    uint8_t layer;
    uint8_t inner_body_layer;
    uint8_t reserved[6];
    aibou_jolt_vec3 up;
    uint64_t user_data;
} aibou_jolt_character_desc;

typedef struct aibou_jolt_cloth_desc {
    aibou_jolt_vec3 position;
    int32_t grid_width;
    int32_t grid_height;
    float spacing;
    uint8_t pin_top_corners;
    uint8_t reserved[3];
    float compliance;
    uint32_t solver_iterations;
    float friction;
    float restitution;
} aibou_jolt_cloth_desc;

typedef struct aibou_jolt_joint_drive {
    aibou_jolt_quat target_local;
    float stiffness;
    float damping;
    float max_torque;
    uint32_t mode; /* 0 off, 1 position, 2 velocity */
} aibou_jolt_joint_drive;

enum {
    AIBOU_JOLT_CONTACT_ADDED = 0,
    AIBOU_JOLT_CONTACT_REMOVED = 1,
    AIBOU_JOLT_GROUND_IN_AIR = 0,
    AIBOU_JOLT_GROUND_ON_GROUND = 1,
    AIBOU_JOLT_GROUND_ON_STEEP_GROUND = 2,
    AIBOU_JOLT_GROUND_NOT_SUPPORTED = 3
};

AIBOU_JOLT_API aibou_jolt_world* aibou_jolt_world_create(const aibou_jolt_vec3* gravity);
AIBOU_JOLT_API void aibou_jolt_world_destroy(aibou_jolt_world* world);
AIBOU_JOLT_API void aibou_jolt_world_set_gravity(aibou_jolt_world* world, aibou_jolt_vec3 gravity);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_gravity(const aibou_jolt_world* world);
AIBOU_JOLT_API uint32_t aibou_jolt_world_get_body_count(const aibou_jolt_world* world);
AIBOU_JOLT_API uint32_t aibou_jolt_world_get_active_body_count(const aibou_jolt_world* world);
AIBOU_JOLT_API uint32_t aibou_jolt_world_get_active_soft_body_count(const aibou_jolt_world* world);
AIBOU_JOLT_API uint32_t aibou_jolt_world_get_constraint_count(const aibou_jolt_world* world);
AIBOU_JOLT_API void aibou_jolt_world_set_layer_collision(aibou_jolt_world* world, uint8_t layer_a, uint8_t layer_b, uint8_t enabled);
AIBOU_JOLT_API void aibou_jolt_world_ignore_collision(aibou_jolt_world* world, uint64_t body_a, uint64_t body_b, uint8_t ignore);
AIBOU_JOLT_API void aibou_jolt_world_step(aibou_jolt_world* world, float delta_time_seconds);
AIBOU_JOLT_API void aibou_jolt_world_shift_origin(aibou_jolt_world* world, aibou_jolt_vec3 delta);
AIBOU_JOLT_API size_t aibou_jolt_world_read_body_states(aibou_jolt_world* world, const uint64_t* handles, size_t count, aibou_jolt_body_state* states);
/* Writes active dynamic rigid-body transforms up to capacity and returns the number written. */
AIBOU_JOLT_API size_t aibou_jolt_world_read_dynamic_transforms(aibou_jolt_world* world, aibou_jolt_transform* transforms, size_t capacity);
AIBOU_JOLT_API size_t aibou_jolt_world_write_body_states(aibou_jolt_world* world, const uint64_t* handles, size_t count, const aibou_jolt_body_state* states);
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_body(aibou_jolt_world* world, const aibou_jolt_body_desc* desc);
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_triangle_mesh_body(aibou_jolt_world* world, const aibou_jolt_vec3* vertices, size_t vertex_count, const uint32_t* indices, size_t index_count, aibou_jolt_vec3 position, aibou_jolt_quat rotation, float friction, float restitution, uint8_t layer, uint64_t user_data);
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_convex_hull_body(aibou_jolt_world* world, const aibou_jolt_vec3* points, size_t point_count, uint32_t motion_type, aibou_jolt_vec3 position, aibou_jolt_quat rotation, float friction, float restitution, uint8_t layer, uint64_t user_data);
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_cloth(aibou_jolt_world* world, const aibou_jolt_cloth_desc* desc);
AIBOU_JOLT_API void aibou_jolt_world_destroy_body(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API uint8_t aibou_jolt_world_is_awake(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_position(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API aibou_jolt_quat aibou_jolt_world_get_rotation(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API void aibou_jolt_world_set_position_rotation(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 position, aibou_jolt_quat rotation);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_linear_velocity(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API void aibou_jolt_world_set_linear_velocity(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 velocity);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_angular_velocity(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API void aibou_jolt_world_set_angular_velocity(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 velocity);
AIBOU_JOLT_API void aibou_jolt_world_move_kinematic(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 position, aibou_jolt_quat rotation, float delta_time_seconds);
AIBOU_JOLT_API void aibou_jolt_world_set_gravity_factor(aibou_jolt_world* world, uint64_t handle, float factor);
AIBOU_JOLT_API void aibou_jolt_world_activate_body(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API void aibou_jolt_world_deactivate_body(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API uint64_t aibou_jolt_world_get_user_data(aibou_jolt_world* world, uint64_t handle);
AIBOU_JOLT_API void aibou_jolt_world_add_force(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 force);
AIBOU_JOLT_API void aibou_jolt_world_add_impulse(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 impulse);
AIBOU_JOLT_API void aibou_jolt_world_add_angular_impulse(aibou_jolt_world* world, uint64_t handle, aibou_jolt_vec3 impulse);
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_character(aibou_jolt_world* world, const aibou_jolt_character_desc* desc, uint64_t* inner_body_handle);
AIBOU_JOLT_API void aibou_jolt_world_update_character(aibou_jolt_world* world, uint64_t character, float delta_time_seconds, aibou_jolt_vec3 desired_velocity);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_character_position(aibou_jolt_world* world, uint64_t character);
AIBOU_JOLT_API void aibou_jolt_world_set_character_position(aibou_jolt_world* world, uint64_t character, aibou_jolt_vec3 position);
AIBOU_JOLT_API aibou_jolt_vec3 aibou_jolt_world_get_character_velocity(aibou_jolt_world* world, uint64_t character);
AIBOU_JOLT_API void aibou_jolt_world_set_character_velocity(aibou_jolt_world* world, uint64_t character, aibou_jolt_vec3 velocity);
AIBOU_JOLT_API uint32_t aibou_jolt_world_get_character_ground_state(aibou_jolt_world* world, uint64_t character);
AIBOU_JOLT_API void aibou_jolt_world_set_character_up(aibou_jolt_world* world, uint64_t character, aibou_jolt_vec3 up);
AIBOU_JOLT_API uint64_t aibou_jolt_world_get_character_inner_body(aibou_jolt_world* world, uint64_t character);
AIBOU_JOLT_API void aibou_jolt_world_destroy_character(aibou_jolt_world* world, uint64_t character);
/* Type 0 distance: anchorA[3], anchorB[3], min, max.
   Type 1 hinge: anchor[3], axis[3], limitMin, limitMax, frictionTorque.
   Type 2 point: pivot[3].
   Type 3 swing-twist: pivot[3], twistAxis[3], normalCone, planeCone, twistMin, twistMax. */
AIBOU_JOLT_API uint64_t aibou_jolt_world_create_constraint(aibou_jolt_world* world, uint32_t type, uint64_t body_a, uint64_t body_b, const float* values);
AIBOU_JOLT_API void aibou_jolt_world_set_joint_drive(aibou_jolt_world* world, uint64_t constraint, const aibou_jolt_joint_drive* drive);
AIBOU_JOLT_API void aibou_jolt_world_destroy_constraint(aibou_jolt_world* world, uint64_t constraint);
AIBOU_JOLT_API uint8_t aibou_jolt_world_try_raycast(aibou_jolt_world* world, aibou_jolt_vec3 origin, aibou_jolt_vec3 direction, float max_distance, uint32_t layer_mask, uint64_t ignore0, uint64_t ignore1, uint8_t include_sensors, aibou_jolt_raycast_hit* hit);
AIBOU_JOLT_API uint8_t aibou_jolt_world_try_dequeue_contact(aibou_jolt_world* world, aibou_jolt_contact_event* contact);
AIBOU_JOLT_API uint64_t aibou_jolt_world_get_dropped_contact_count(const aibou_jolt_world* world);
AIBOU_JOLT_API void aibou_jolt_world_drain_contacts(aibou_jolt_world* world);

#ifdef __cplusplus
}
#endif
