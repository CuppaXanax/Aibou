#![allow(dead_code)]

#[path = "../../rust-dod/src/main.rs"]
mod simulation;

use bevy_ecs::prelude::*;
use bevy_ecs::schedule::Schedule;
use std::time::Instant;

const COUNT: usize = 100_000;
const WARMUP: usize = 20;
const MEASURED: usize = 120;
const REPLAY: usize = 12;
const SEED: u64 = 0x484D494D43483101;

#[derive(Resource)]
struct SimResource(simulation::Simulation);

#[derive(Component, Clone)]
struct Participant {
    id: usize,
    x: i32,
    y: i32,
    vx: i32,
    vy: i32,
    speed: i32,
    boldness: i32,
    loyalty: i32,
    preferred: i32,
    partner: i32,
    state: i32,
    target: i32,
    possess_until: i32,
    possessed_by: i32,
}

#[derive(Component, Clone)]
struct Chair {
    id: usize,
    x: i32,
    y: i32,
    vx: i32,
    vy: i32,
    occupant: i32,
    reserved_by: i32,
    haunted_by: i32,
    active: i32,
    reserve_until: i32,
}

#[derive(SystemSet, Debug, Hash, PartialEq, Eq, Clone)]
enum TickPhase {
    Extract,
    Simulate,
    Apply,
}

fn extract_components(
    mut sim: ResMut<SimResource>,
    participants: Query<&Participant>,
    chairs: Query<&Chair>,
) {
    let data = &mut sim.0;
    for person in &participants {
        let i = person.id;
        data.x[i] = person.x;
        data.y[i] = person.y;
        data.vx[i] = person.vx;
        data.vy[i] = person.vy;
        data.speed[i] = person.speed;
        data.boldness[i] = person.boldness;
        data.loyalty[i] = person.loyalty;
        data.preferred[i] = person.preferred;
        data.partner[i] = person.partner;
        data.state[i] = person.state;
        data.target[i] = person.target;
        data.possess_until[i] = person.possess_until;
        data.possessed_by[i] = person.possessed_by;
    }
    for chair in &chairs {
        let i = chair.id;
        data.chair_x[i] = chair.x;
        data.chair_y[i] = chair.y;
        data.chair_vx[i] = chair.vx;
        data.chair_vy[i] = chair.vy;
        data.occupant[i] = chair.occupant;
        data.reserved_by[i] = chair.reserved_by;
        data.haunted_by[i] = chair.haunted_by;
        data.active[i] = chair.active;
        data.reserve_until[i] = chair.reserve_until;
    }
}

fn simulate_tick(mut sim: ResMut<SimResource>) {
    sim.0.tick();
}

fn apply_participants(sim: Res<SimResource>, mut query: Query<&mut Participant>) {
    let data = &sim.0;
    for mut person in &mut query {
        let i = person.id;
        person.x = data.x[i];
        person.y = data.y[i];
        person.vx = data.vx[i];
        person.vy = data.vy[i];
        person.speed = data.speed[i];
        person.boldness = data.boldness[i];
        person.loyalty = data.loyalty[i];
        person.preferred = data.preferred[i];
        person.partner = data.partner[i];
        person.state = data.state[i];
        person.target = data.target[i];
        person.possess_until = data.possess_until[i];
        person.possessed_by = data.possessed_by[i];
    }
}

fn apply_chairs(sim: Res<SimResource>, mut query: Query<&mut Chair>) {
    let data = &sim.0;
    for mut chair in &mut query {
        let i = chair.id;
        chair.x = data.chair_x[i];
        chair.y = data.chair_y[i];
        chair.vx = data.chair_vx[i];
        chair.vy = data.chair_vy[i];
        chair.occupant = data.occupant[i];
        chair.reserved_by = data.reserved_by[i];
        chair.haunted_by = data.haunted_by[i];
        chair.active = data.active[i];
        chair.reserve_until = data.reserve_until[i];
    }
}

fn sync_components_from_sim(world: &mut World) {
    let sim = world.remove_resource::<SimResource>().unwrap();
    {
        let mut query = world.query::<&mut Participant>();
        for mut person in query.iter_mut(world) {
            let i = person.id;
            person.x = sim.0.x[i];
            person.y = sim.0.y[i];
            person.vx = sim.0.vx[i];
            person.vy = sim.0.vy[i];
            person.speed = sim.0.speed[i];
            person.boldness = sim.0.boldness[i];
            person.loyalty = sim.0.loyalty[i];
            person.preferred = sim.0.preferred[i];
            person.partner = sim.0.partner[i];
            person.state = sim.0.state[i];
            person.target = sim.0.target[i];
            person.possess_until = sim.0.possess_until[i];
            person.possessed_by = sim.0.possessed_by[i];
        }
    }
    {
        let mut query = world.query::<&mut Chair>();
        for mut chair in query.iter_mut(world) {
            let i = chair.id;
            chair.x = sim.0.chair_x[i];
            chair.y = sim.0.chair_y[i];
            chair.vx = sim.0.chair_vx[i];
            chair.vy = sim.0.chair_vy[i];
            chair.occupant = sim.0.occupant[i];
            chair.reserved_by = sim.0.reserved_by[i];
            chair.haunted_by = sim.0.haunted_by[i];
            chair.active = sim.0.active[i];
            chair.reserve_until = sim.0.reserve_until[i];
        }
    }
    world.insert_resource(sim);
}

fn make_schedule() -> Schedule {
    let mut schedule = Schedule::default();
    schedule.configure_sets((TickPhase::Extract, TickPhase::Simulate, TickPhase::Apply).chain());
    schedule.add_systems(extract_components.in_set(TickPhase::Extract));
    schedule.add_systems(simulate_tick.in_set(TickPhase::Simulate));
    schedule.add_systems((apply_participants, apply_chairs).in_set(TickPhase::Apply));
    schedule
}

fn run_version(version: i32) {
    let sim = simulation::Simulation::new(COUNT, version, SEED);
    let mut world = World::new();
    for i in 0..COUNT {
        world.spawn(Participant {
            id: i,
            x: sim.x[i],
            y: sim.y[i],
            vx: sim.vx[i],
            vy: sim.vy[i],
            speed: sim.speed[i],
            boldness: sim.boldness[i],
            loyalty: sim.loyalty[i],
            preferred: sim.preferred[i],
            partner: sim.partner[i],
            state: sim.state[i],
            target: sim.target[i],
            possess_until: sim.possess_until[i],
            possessed_by: sim.possessed_by[i],
        });
    }
    for i in 0..COUNT {
        world.spawn(Chair {
            id: i,
            x: sim.chair_x[i],
            y: sim.chair_y[i],
            vx: sim.chair_vx[i],
            vy: sim.chair_vy[i],
            occupant: sim.occupant[i],
            reserved_by: sim.reserved_by[i],
            haunted_by: sim.haunted_by[i],
            active: sim.active[i],
            reserve_until: sim.reserve_until[i],
        });
    }
    world.insert_resource(SimResource(sim));
    let mut schedule = make_schedule();
    for _ in 0..WARMUP {
        schedule.run(&mut world);
    }

    let mut samples = [0.0_f64; MEASURED];
    let mut checksum = 0_u64;
    for sample in &mut samples {
        let started = Instant::now();
        schedule.run(&mut world);
        checksum = world.resource::<SimResource>().0.digest();
        *sample = started.elapsed().as_secs_f64() * 1000.0;
    }

    let mut replay_checksum = 0_u64;
    if version == 8 {
        let snapshot = world.resource::<SimResource>().0.clone();
        for _ in 0..REPLAY {
            schedule.run(&mut world);
            replay_checksum = world.resource::<SimResource>().0.digest();
        }
        let forward_digest = replay_checksum;
        world.resource_mut::<SimResource>().0 = snapshot;
        sync_components_from_sim(&mut world);
        for _ in 0..REPLAY {
            schedule.run(&mut world);
            replay_checksum = world.resource::<SimResource>().0.digest();
        }
        assert_eq!(
            forward_digest, replay_checksum,
            "V8 rollback replay diverged"
        );
    }

    samples.sort_unstable_by(f64::total_cmp);
    let p50 = samples[MEASURED / 2];
    let p99 = samples[(MEASURED as f64 * 0.99).ceil() as usize - 1];
    let total_ms: f64 = samples.iter().sum();
    let tps = MEASURED as f64 * 1000.0 / total_ms;
    println!(
        "RESULT|{}|{:.6}|{:.6}|{:.2}|0|{:016X}|{:016X}|{:.2}",
        version,
        p50,
        p99,
        tps,
        checksum,
        replay_checksum,
        simulation::peak_rss_mb()
    );
}

fn main() {
    if std::env::args().nth(1).as_deref() == Some("--startup-probe") {
        println!("STARTUP_OK");
        return;
    }
    for version in 1..=8 {
        run_version(version);
    }
}
