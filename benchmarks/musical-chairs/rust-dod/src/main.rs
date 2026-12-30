use rayon::ThreadPool;
use rayon::prelude::*;
use std::time::Instant;

const COUNT: usize = 100_000;
const WARMUP: usize = 20;
const MEASURED: usize = 120;
const REPLAY: usize = 12;
const SEED: u64 = 0x484D494D43483101;
const ROUND: i32 = 32;
const EXORCISM_PERIOD: i32 = 64;
const SEARCHING: i32 = 0;
const SEATED: i32 = 1;
const GHOST: i32 = 2;
const POSSESSING: i32 = 3;

#[derive(Clone, Copy, Default)]
struct CandidatePrep {
    chair_a: i32,
    chair_b: i32,
    score_a: i64,
    score_b: i64,
    partner_target: i32,
    partner_seated: bool,
}

#[derive(Clone)]
pub struct Simulation {
    pub version: i32,
    pub tick: i32,
    pub rng_state: u64,
    pub x: Vec<i32>,
    pub y: Vec<i32>,
    pub vx: Vec<i32>,
    pub vy: Vec<i32>,
    pub speed: Vec<i32>,
    pub boldness: Vec<i32>,
    pub loyalty: Vec<i32>,
    pub preferred: Vec<i32>,
    pub partner: Vec<i32>,
    pub state: Vec<i32>,
    pub target: Vec<i32>,
    pub possess_until: Vec<i32>,
    pub possessed_by: Vec<i32>,
    pub chair_x: Vec<i32>,
    pub chair_y: Vec<i32>,
    pub chair_vx: Vec<i32>,
    pub chair_vy: Vec<i32>,
    pub occupant: Vec<i32>,
    pub reserved_by: Vec<i32>,
    pub haunted_by: Vec<i32>,
    pub active: Vec<i32>,
    pub reserve_until: Vec<i32>,
    next_x: Vec<i32>,
    next_y: Vec<i32>,
    next_vx: Vec<i32>,
    next_vy: Vec<i32>,
    haunt_chair: Vec<i32>,
    possession_victim: Vec<i32>,
    candidate_prep: Vec<CandidatePrep>,
}

impl Simulation {
    pub fn new(count: usize, version: i32, seed: u64) -> Self {
        let mut sim = Self {
            version,
            tick: 0,
            rng_state: seed,
            x: vec![0; count],
            y: vec![0; count],
            vx: vec![0; count],
            vy: vec![0; count],
            speed: vec![0; count],
            boldness: vec![0; count],
            loyalty: vec![0; count],
            preferred: vec![0; count],
            partner: vec![0; count],
            state: vec![SEARCHING; count],
            target: vec![-1; count],
            possess_until: vec![0; count],
            possessed_by: vec![-1; count],
            chair_x: vec![0; count],
            chair_y: vec![0; count],
            chair_vx: vec![0; count],
            chair_vy: vec![0; count],
            occupant: vec![-1; count],
            reserved_by: vec![-1; count],
            haunted_by: vec![-1; count],
            active: vec![1; count],
            reserve_until: vec![0; count],
            next_x: vec![0; count],
            next_y: vec![0; count],
            next_vx: vec![0; count],
            next_vy: vec![0; count],
            haunt_chair: vec![0; count],
            possession_victim: vec![0; count],
            candidate_prep: vec![CandidatePrep::default(); count],
        };
        for i in 0..count {
            sim.chair_x[i] = (sim.next_random() % 4096) as i32;
            sim.chair_y[i] = (sim.next_random() % 4096) as i32;
            sim.chair_vx[i] = (sim.next_random() % 7) as i32 - 3;
            sim.chair_vy[i] = (sim.next_random() % 7) as i32 - 3;
        }
        for i in 0..count {
            sim.x[i] = (sim.next_random() % 4096) as i32;
            sim.y[i] = (sim.next_random() % 4096) as i32;
            sim.vx[i] = (sim.next_random() % 7) as i32 - 3;
            sim.vy[i] = (sim.next_random() % 7) as i32 - 3;
            sim.speed[i] = (sim.next_random() % 8) as i32 + 1;
            sim.boldness[i] = (sim.next_random() % 256) as i32;
            sim.loyalty[i] = (sim.next_random() % 256) as i32;
            sim.preferred[i] = (sim.next_random() % count as u64) as i32;
            sim.partner[i] = (i ^ 1) as i32;
        }
        sim
    }

    fn next_random(&mut self) -> u64 {
        self.rng_state = self.rng_state.wrapping_add(0x9E3779B97F4A7C15);
        let mut value = self.rng_state;
        value = (value ^ (value >> 30)).wrapping_mul(0xBF58476D1CE4E5B9);
        value = (value ^ (value >> 27)).wrapping_mul(0x94D049BB133111EB);
        value ^ (value >> 31)
    }

    pub fn tick(&mut self, pool: &ThreadPool) {
        let tick = self.tick;
        if tick % ROUND == 0 {
            self.reset_round(tick % EXORCISM_PERIOD == 0);
        }
        if self.version >= 4 {
            self.move_chairs(pool);
        }
        if self.version >= 2 {
            self.expire_reservations(tick);
            self.resolve_reservations(tick);
        }

        self.prepare_participant_movement(pool);
        self.prepare_candidate_scoring(tick, pool);
        for i in 0..self.x.len() {
            let state = self.state[i];
            if state == POSSESSING && self.possess_until[i] <= tick {
                self.state[i] = SEARCHING;
                self.target[i] = -1;
                self.possessed_by[i] = -1;
            }
            if self.state[i] == SEARCHING || self.state[i] == POSSESSING {
                self.x[i] = self.next_x[i];
                self.y[i] = self.next_y[i];
                self.vx[i] = self.next_vx[i];
                self.vy[i] = self.next_vy[i];
                self.try_seat(i, tick);
            } else if state == SEATED && self.version >= 3 {
                self.try_seat(i, tick);
            }
        }

        if tick % ROUND == ROUND - 1 && self.version >= 6 {
            for i in 0..self.x.len() {
                if self.state[i] == SEARCHING {
                    self.state[i] = GHOST;
                    self.target[i] = -1;
                }
            }
        }
        if self.version >= 6 {
            self.prepare_haunting(tick, pool);
            self.apply_haunting(tick);
        }
        self.tick = tick + 1;
    }

    fn reset_round(&mut self, exorcise: bool) {
        for i in 0..self.x.len() {
            if self.state[i] == SEATED
                || (exorcise && self.state[i] == GHOST)
                || self.state[i] == POSSESSING
            {
                self.state[i] = SEARCHING;
                self.possess_until[i] = 0;
                self.possessed_by[i] = -1;
            }
            self.target[i] = -1;
            self.occupant[i] = -1;
            self.reserved_by[i] = -1;
            self.haunted_by[i] = -1;
            self.reserve_until[i] = 0;
        }
    }

    fn move_chairs(&mut self, pool: &ThreadPool) {
        const CHUNK: usize = 2048;
        let chunks = self
            .chair_x
            .par_chunks_mut(CHUNK)
            .zip(self.chair_y.par_chunks_mut(CHUNK))
            .zip(self.chair_vx.par_chunks_mut(CHUNK))
            .zip(self.chair_vy.par_chunks_mut(CHUNK))
            .zip(self.active.par_chunks(CHUNK));
        pool.install(|| {
            chunks.enumerate().for_each(
                |(_chunk, ((((chair_x, chair_y), chair_vx), chair_vy), active))| {
                    for offset in 0..chair_x.len() {
                        if active[offset] == 0 {
                            continue;
                        }
                        Self::move_axis(&mut chair_x[offset], &mut chair_vx[offset], 1);
                        Self::move_axis(&mut chair_y[offset], &mut chair_vy[offset], 1);
                    }
                },
            );
        });
    }

    fn prepare_participant_movement(&mut self, pool: &ThreadPool) {
        const CHUNK: usize = 2048;
        let chunks = self
            .next_x
            .par_chunks_mut(CHUNK)
            .zip(self.next_y.par_chunks_mut(CHUNK))
            .zip(self.next_vx.par_chunks_mut(CHUNK))
            .zip(self.next_vy.par_chunks_mut(CHUNK))
            .zip(self.x.par_chunks(CHUNK))
            .zip(self.y.par_chunks(CHUNK))
            .zip(self.vx.par_chunks(CHUNK))
            .zip(self.vy.par_chunks(CHUNK))
            .zip(self.speed.par_chunks(CHUNK));
        pool.install(|| {
            chunks.enumerate().for_each(
                |(
                    _chunk,
                    ((((((((next_x, next_y), next_vx), next_vy), x), y), vx), vy), speed),
                )| {
                    for i in 0..x.len() {
                        next_x[i] = x[i];
                        next_y[i] = y[i];
                        next_vx[i] = vx[i];
                        next_vy[i] = vy[i];
                        Self::move_axis(&mut next_x[i], &mut next_vx[i], speed[i]);
                        Self::move_axis(&mut next_y[i], &mut next_vy[i], speed[i]);
                    }
                },
            );
        });
    }

    fn prepare_candidate_scoring(&mut self, tick: i32, pool: &ThreadPool) {
        let version = self.version;
        let count = self.x.len() as i64;
        let state = &self.state;
        let preferred = &self.preferred;
        let partner = &self.partner;
        let target = &self.target;
        let speed = &self.speed;
        let boldness = &self.boldness;
        let loyalty = &self.loyalty;
        let chair_x = &self.chair_x;
        let chair_y = &self.chair_y;
        let preparations = &mut self.candidate_prep;
        pool.install(|| {
            preparations
                .par_iter_mut()
                .enumerate()
                .for_each(|(person, preparation)| {
                    let partner_id = partner[person] as usize;
                    let partner_seated = version >= 3 && state[partner_id] == SEATED;
                    let partner_target = if partner_seated {
                        target[partner_id]
                    } else {
                        -1
                    };
                    let start = (preferred[person] as i64
                        + (tick as i64 * speed[person] as i64 + boldness[person] as i64) % count)
                        % count;
                    let chair_a = if partner_seated {
                        let adjacent = partner_target + if person & 1 == 0 { -1 } else { 1 };
                        if adjacent >= 0 && adjacent < count as i32 {
                            adjacent
                        } else {
                            start as i32
                        }
                    } else {
                        start as i32
                    };
                    let chair_b = ((start + 1) % count) as i32;
                    preparation.chair_a = chair_a;
                    preparation.chair_b = chair_b;
                    preparation.partner_target = partner_target;
                    preparation.partner_seated = partner_seated;
                    preparation.score_a = Self::candidate_score_values(
                        preferred,
                        loyalty,
                        chair_x,
                        chair_y,
                        person,
                        chair_a,
                        partner_target,
                        partner_seated,
                    );
                    preparation.score_b = Self::candidate_score_values(
                        preferred,
                        loyalty,
                        chair_x,
                        chair_y,
                        person,
                        chair_b,
                        partner_target,
                        partner_seated,
                    );
                });
        });
    }

    #[inline]
    fn move_axis(position: &mut i32, velocity: &mut i32, scale: i32) {
        let next = *position + *velocity * scale;
        if next < 0 {
            *position = 0;
            *velocity = -*velocity;
        } else if next > 4095 {
            *position = 4095;
            *velocity = -*velocity;
        } else {
            *position = next;
        }
    }

    fn resolve_reservations(&mut self, tick: i32) {
        for i in 0..self.x.len() {
            let chair = self.target[i];
            if self.state[i] != SEARCHING || chair < 0 {
                continue;
            }
            let chair = chair as usize;
            if self.reserved_by[chair] == i as i32
                && tick <= self.reserve_until[chair]
                && self.occupant[chair] < 0
                && self.active[chair] != 0
            {
                self.occupant[chair] = i as i32;
                self.reserved_by[chair] = -1;
                self.state[i] = SEATED;
            } else if self.reserved_by[chair] == i as i32 && tick > self.reserve_until[chair] {
                self.reserved_by[chair] = -1;
                self.target[i] = -1;
            }
        }
    }

    fn expire_reservations(&mut self, tick: i32) {
        for chair in 0..self.x.len() {
            let owner = self.reserved_by[chair];
            if owner < 0 {
                continue;
            }
            let person = owner as usize;
            if tick <= self.reserve_until[chair]
                && self.state[person] == SEARCHING
                && self.target[person] == chair as i32
            {
                continue;
            }
            self.reserved_by[chair] = -1;
            if self.target[person] == chair as i32 {
                self.target[person] = -1;
            }
        }
    }

    fn try_seat(&mut self, person: usize, tick: i32) {
        if self.version >= 3 && self.state[person] == SEATED {
            let partner = self.partner[person] as usize;
            if person < partner
                && self.state[partner] == SEATED
                && (self.target[person] - self.target[partner]).abs() != 1
                && self.loyalty[person] > 192
                && tick & 7 == 0
            {
                self.occupant[self.target[person] as usize] = -1;
                self.state[person] = SEARCHING;
                self.target[person] = -1;
            }
        }
        if self.version >= 2 && self.target[person] >= 0 {
            return;
        }
        if self.state[person] != SEARCHING && self.state[person] != POSSESSING {
            return;
        }
        let count = self.x.len() as i64;
        let partner = self.partner[person] as usize;
        let partner_seated = self.version >= 3 && self.state[partner] == SEATED;
        let prepared = self.candidate_prep[person];
        let use_prepared = partner_seated == prepared.partner_seated
            && (!partner_seated || self.target[partner] == prepared.partner_target);
        let mut best_chair = -1_i32;
        let mut best_score = i64::MIN;
        for option in 0..2_i64 {
            let (chair, score) = if use_prepared {
                if option == 0 {
                    (prepared.chair_a, prepared.score_a)
                } else {
                    (prepared.chair_b, prepared.score_b)
                }
            } else {
                let start = (self.preferred[person] as i64
                    + (tick as i64 * self.speed[person] as i64 + self.boldness[person] as i64)
                        % count)
                    % count;
                let mut chair = ((start + option) % count) as i32;
                if partner_seated && option == 0 {
                    let adjacent = self.target[partner] + if person & 1 == 0 { -1 } else { 1 };
                    if adjacent >= 0 && adjacent < count as i32 {
                        chair = adjacent;
                    }
                }
                (
                    chair,
                    self.candidate_score(person, chair, self.target[partner], partner_seated),
                )
            };
            if score > best_score {
                best_score = score;
                best_chair = chair;
            }
        }

        for option in 0..2_i32 {
            let chair = if option == 0 {
                best_chair
            } else {
                (best_chair + 1) % count as i32
            };
            if chair < 0 || self.active[chair as usize] == 0 {
                continue;
            }
            let chair_index = chair as usize;
            let ghost = self.haunted_by[chair_index];
            if self.version >= 6
                && ghost >= 0
                && self.boldness[person] < self.boldness[ghost as usize]
            {
                continue;
            }
            let occupant = self.occupant[chair_index];
            if occupant >= 0 {
                if self.version < 5 || self.boldness[person] <= self.boldness[occupant as usize] {
                    continue;
                }
                self.state[occupant as usize] = SEARCHING;
                self.target[occupant as usize] = -1;
                self.occupant[chair_index] = -1;
            }
            if self.version >= 2 {
                if self.reserved_by[chair_index] >= 0
                    && self.reserved_by[chair_index] != person as i32
                {
                    continue;
                }
                self.reserved_by[chair_index] = person as i32;
                self.reserve_until[chair_index] = tick + 1;
                self.target[person] = chair;
                return;
            }
            self.occupant[chair_index] = person as i32;
            self.state[person] = SEATED;
            self.target[person] = chair;
            return;
        }
    }

    #[inline]
    fn candidate_score(
        &self,
        person: usize,
        chair: i32,
        partner_target: i32,
        partner_seated: bool,
    ) -> i64 {
        Self::candidate_score_values(
            &self.preferred,
            &self.loyalty,
            &self.chair_x,
            &self.chair_y,
            person,
            chair,
            partner_target,
            partner_seated,
        )
    }

    fn candidate_score_values(
        preferred: &[i32],
        loyalty: &[i32],
        chair_x: &[i32],
        chair_y: &[i32],
        person: usize,
        chair: i32,
        partner_target: i32,
        partner_seated: bool,
    ) -> i64 {
        let mut score = if chair == preferred[person] { 100 } else { 0 };
        if !partner_seated {
            return score;
        }
        let chair_distance = (chair - partner_target).abs();
        let target = partner_target as usize;
        let spatial_distance = (chair_x[chair as usize] - chair_x[target]).abs()
            + (chair_y[chair as usize] - chair_y[target]).abs();
        score += if chair_distance == 1 {
            2048
        } else {
            512 / (1 + chair_distance)
        } as i64;
        score += (256 / (1 + spatial_distance)) as i64;
        score += (loyalty[person] / 32) as i64;
        score
    }

    fn prepare_haunting(&mut self, tick: i32, pool: &ThreadPool) {
        let count = self.x.len() as i32;
        let preferred = &self.preferred;
        let haunt_chair = &mut self.haunt_chair;
        let possession_victim = &mut self.possession_victim;
        pool.install(|| {
            haunt_chair
                .par_iter_mut()
                .zip(possession_victim.par_iter_mut())
                .enumerate()
                .for_each(|(ghost, (chair, victim))| {
                    *chair = (preferred[ghost] + tick * 31 + ghost as i32 * 17) % count;
                    *victim =
                        ((ghost as i64 * 48271 + tick as i64 * 69621 + preferred[ghost] as i64)
                            % count as i64) as i32;
                });
        });
    }

    fn apply_haunting(&mut self, tick: i32) {
        for ghost in 0..self.x.len() {
            if self.state[ghost] != GHOST {
                continue;
            }
            let chair = self.haunt_chair[ghost] as usize;
            if self.haunted_by[chair] < 0 {
                self.haunted_by[chair] = ghost as i32;
            }
            if self.version < 7 || (ghost as i32 + tick) % 7 != 0 {
                continue;
            }
            let victim = self.possession_victim[ghost] as usize;
            if self.state[victim] == GHOST || self.state[victim] == POSSESSING {
                continue;
            }
            let occupied = self.target[victim];
            if occupied >= 0 && self.occupant[occupied as usize] == victim as i32 {
                self.occupant[occupied as usize] = -1;
            }
            self.state[victim] = POSSESSING;
            self.target[victim] = -1;
            self.possess_until[victim] = tick + 1 + (self.speed[ghost] & 3);
            self.possessed_by[victim] = ghost as i32;
        }
    }

    pub fn digest(&self) -> u64 {
        let mut hash = 14695981039346656037_u64;
        add_i32(&mut hash, self.version);
        add_i32(&mut hash, self.tick);
        add_u64(&mut hash, self.rng_state);
        for i in 0..self.x.len() {
            for value in [
                self.x[i],
                self.y[i],
                self.vx[i],
                self.vy[i],
                self.speed[i],
                self.boldness[i],
                self.loyalty[i],
                self.preferred[i],
                self.partner[i],
                self.state[i],
                self.target[i],
                self.possess_until[i],
                self.possessed_by[i],
            ] {
                add_i32(&mut hash, value);
            }
        }
        for i in 0..self.x.len() {
            for value in [
                self.chair_x[i],
                self.chair_y[i],
                self.chair_vx[i],
                self.chair_vy[i],
                self.occupant[i],
                self.reserved_by[i],
                self.haunted_by[i],
                self.active[i],
                self.reserve_until[i],
            ] {
                add_i32(&mut hash, value);
            }
        }
        hash
    }
}

#[inline]
fn add_i32(hash: &mut u64, value: i32) {
    for byte in value.to_le_bytes() {
        *hash = (*hash ^ byte as u64).wrapping_mul(1099511628211);
    }
}

#[inline]
fn add_u64(hash: &mut u64, value: u64) {
    for byte in value.to_le_bytes() {
        *hash = (*hash ^ byte as u64).wrapping_mul(1099511628211);
    }
}

pub fn peak_rss_mb() -> f64 {
    #[cfg(windows)]
    {
        use std::ffi::c_void;
        #[repr(C)]
        struct MemoryCounters {
            cb: u32,
            page_fault_count: u32,
            peak_working_set_size: usize,
            working_set_size: usize,
            quota_peak_paged_pool_usage: usize,
            quota_paged_pool_usage: usize,
            quota_peak_non_paged_pool_usage: usize,
            quota_non_paged_pool_usage: usize,
            pagefile_usage: usize,
            peak_pagefile_usage: usize,
            private_usage: usize,
        }
        #[link(name = "kernel32")]
        unsafe extern "system" {
            fn GetCurrentProcess() -> *mut c_void;
        }
        #[link(name = "psapi")]
        unsafe extern "system" {
            fn GetProcessMemoryInfo(
                process: *mut c_void,
                counters: *mut MemoryCounters,
                size: u32,
            ) -> i32;
        }
        let mut counters = MemoryCounters {
            cb: std::mem::size_of::<MemoryCounters>() as u32,
            page_fault_count: 0,
            peak_working_set_size: 0,
            working_set_size: 0,
            quota_peak_paged_pool_usage: 0,
            quota_paged_pool_usage: 0,
            quota_peak_non_paged_pool_usage: 0,
            quota_non_paged_pool_usage: 0,
            pagefile_usage: 0,
            peak_pagefile_usage: 0,
            private_usage: 0,
        };
        let ok = unsafe { GetProcessMemoryInfo(GetCurrentProcess(), &mut counters, counters.cb) };
        if ok != 0 {
            counters.peak_working_set_size as f64 / (1024.0 * 1024.0)
        } else {
            0.0
        }
    }
    #[cfg(not(windows))]
    {
        0.0
    }
}

fn run_version(version: i32, pool: &rayon::ThreadPool) {
    let mut sim = Simulation::new(COUNT, version, SEED);
    for _ in 0..WARMUP {
        sim.tick(pool);
    }
    let mut samples = [0.0_f64; MEASURED];
    let mut checksum = 0_u64;
    for sample in &mut samples {
        let started = Instant::now();
        sim.tick(pool);
        checksum = sim.digest();
        *sample = started.elapsed().as_secs_f64() * 1000.0;
    }

    let mut replay_checksum = 0;
    if version == 8 {
        let snapshot = sim.clone();
        for _ in 0..REPLAY {
            sim.tick(pool);
            replay_checksum = sim.digest();
        }
        let forward_digest = replay_checksum;
        sim = snapshot;
        for _ in 0..REPLAY {
            sim.tick(pool);
            replay_checksum = sim.digest();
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
        peak_rss_mb()
    );
}

fn main() {
    let args: Vec<String> = std::env::args().collect();
    if args.iter().any(|arg| arg == "--startup-probe") {
        println!("STARTUP_OK");
        return;
    }
    let threads = match args.iter().position(|arg| arg == "--threads") {
        Some(index) if index + 1 < args.len() => match args[index + 1].parse::<usize>() {
            Ok(threads) if threads > 0 => threads,
            _ => {
                eprintln!("--threads must be a positive integer");
                std::process::exit(2);
            }
        },
        Some(_) => {
            eprintln!("--threads requires a positive integer");
            std::process::exit(2);
        }
        None => 1,
    };
    let pool = rayon::ThreadPoolBuilder::new()
        .num_threads(threads)
        .build()
        .expect("could not create Rayon thread pool");
    for version in 1..=8 {
        run_version(version, &pool);
    }
}
