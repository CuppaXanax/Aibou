using System.Numerics;
using System.Runtime.CompilerServices;
using Aibou.Animation.Curves;
using Aibou.Core.Math;
using Aibou.Rendering;
using Aibou.Shaders;
using Aibou.VFX;
using Xunit;

namespace Aibou.UnitTests;

public sealed class VFXTests
{
    [Fact]
    public void VFXStructs_MatchExpectedBlittableSizes()
    {
        Assert.Equal(64, Unsafe.SizeOf<VFXParticle>());
        Assert.Equal(64, Unsafe.SizeOf<GpuParticleSimConstants>());
        Assert.Equal(48, Unsafe.SizeOf<RibbonVertex>());
    }

    [Fact]
    public void ParticleEmitter_RateEmissionAndBursts_SpawnDeterministically()
    {
        var desc = new VFXEmitterDescriptor
        {
            Name = "Sparks",
            MaxParticles = 256,
            EmissionRate = 10f,
            MinLifetime = 5f,
            MaxLifetime = 5f,
            Looping = false,
            Duration = 5f,
            Bursts =
            [
                new VFXBurst(Time: 0.1f, Count: 12, Cycles: 2, Interval: 0.2f),
            ],
        };

        var emitterA = new ParticleEmitter(desc, seed: 42u);
        var emitterB = new ParticleEmitter(desc, seed: 42u);

        for (int i = 0; i < 10; i++)
        {
            emitterA.Step(0.05f);
            emitterB.Step(0.05f);
        }

        // Elapsed = 0.5s: 10/s * 0.5s = 5 rate particles + 2 burst cycles * 12 = 24 => 29 active.
        Assert.Equal(29, emitterA.ActiveCount);
        Assert.Equal(emitterA.ActiveCount, emitterB.ActiveCount);

        ReadOnlySpan<VFXParticle> particlesA = emitterA.ActiveParticles;
        ReadOnlySpan<VFXParticle> particlesB = emitterB.ActiveParticles;
        for (int i = 0; i < particlesA.Length; i++)
        {
            Assert.Equal(particlesA[i].Position, particlesB[i].Position);
            Assert.Equal(particlesA[i].Velocity, particlesB[i].Velocity);
            Assert.Equal(1u, particlesA[i].Alive);
        }
    }

    [Fact]
    public void ParticleEmitter_Shapes_SphereConeAndBox_StayWithinBounds()
    {
        // Sphere: all spawned positions stay within radius 2.5.
        var sphereDesc = new VFXEmitterDescriptor
        {
            MaxParticles = 128,
            EmissionRate = 0f,
            Shape = VFXEmitterShape.Sphere,
            ShapeExtents = new Vector3(2.5f, 2.5f, 2.5f),
            MinSpeed = 0f,
            MaxSpeed = 0f,
            MinLifetime = 2f,
            MaxLifetime = 2f,
            Gravity = Vector3.Zero,
        };
        var sphereEmitter = new ParticleEmitter(sphereDesc, seed: 101u);
        sphereEmitter.Emit(100);
        Assert.Equal(100, sphereEmitter.ActiveCount);
        foreach (VFXParticle p in sphereEmitter.ActiveParticles)
        {
            Assert.True(p.Position.Length() <= 2.5001f);
        }

        // Cone: all velocity directions stay within ConeAngleRadians of +Y.
        float halfAngle = MathF.PI / 8f;
        float minCos = MathF.Cos(halfAngle) - 1e-4f;
        var coneDesc = new VFXEmitterDescriptor
        {
            MaxParticles = 128,
            EmissionRate = 0f,
            Shape = VFXEmitterShape.Cone,
            ConeAngleRadians = halfAngle,
            MinSpeed = 4f,
            MaxSpeed = 4f,
            MinLifetime = 2f,
            MaxLifetime = 2f,
            Gravity = Vector3.Zero,
        };
        var coneEmitter = new ParticleEmitter(coneDesc, seed: 202u);
        coneEmitter.Emit(100);
        foreach (VFXParticle p in coneEmitter.ActiveParticles)
        {
            Vector3 dir = Vector3.Normalize(p.Velocity);
            Assert.True(Vector3.Dot(dir, Vector3.UnitY) >= minCos);
        }

        // Box: all spawned positions stay within [-extents, +extents].
        var boxExtents = new Vector3(1.5f, 0.5f, 3.0f);
        var boxDesc = new VFXEmitterDescriptor
        {
            MaxParticles = 128,
            EmissionRate = 0f,
            Shape = VFXEmitterShape.Box,
            ShapeExtents = boxExtents,
            MinSpeed = 0f,
            MaxSpeed = 0f,
            MinLifetime = 2f,
            MaxLifetime = 2f,
            Gravity = Vector3.Zero,
        };
        var boxEmitter = new ParticleEmitter(boxDesc, seed: 303u);
        boxEmitter.Emit(100);
        foreach (VFXParticle p in boxEmitter.ActiveParticles)
        {
            Assert.InRange(p.Position.X, -boxExtents.X, boxExtents.X);
            Assert.InRange(p.Position.Y, -boxExtents.Y, boxExtents.Y);
            Assert.InRange(p.Position.Z, -boxExtents.Z, boxExtents.Z);
        }
    }

    [Fact]
    public void ParticleEmitter_GravityFloorBounce_AndLifecycleEvents_WorkCorrectly()
    {
        var desc = new VFXEmitterDescriptor
        {
            MaxParticles = 16,
            EmissionRate = 0f,
            Shape = VFXEmitterShape.Point,
            MinSpeed = 0f,
            MaxSpeed = 0f,
            MinLifetime = 0.6f,
            MaxLifetime = 0.6f,
            Gravity = new Vector3(0f, -10f, 0f),
            Drag = 0f,
        };

        var emitter = new ParticleEmitter(desc, seed: 7u)
        {
            Position = new Vector3(0f, 0.5f, 0f),
            EnableFloorCollision = true,
            FloorY = 0f,
            BounceRestitution = 0.8f,
        };

        int spawns = 0;
        int collisions = 0;
        int deaths = 0;
        Action<VFXParticleEvent> onEvent = ev =>
        {
            switch (ev.Kind)
            {
                case VFXParticleEventKind.Spawn:
                    spawns++;
                    break;
                case VFXParticleEventKind.Collision:
                    collisions++;
                    Assert.True(ev.Velocity.Y > 0f);
                    Assert.Equal(0f, ev.Position.Y, precision: 4);
                    break;
                case VFXParticleEventKind.Death:
                    deaths++;
                    break;
            }
        };

        emitter.Emit(1, onEvent);
        Assert.Equal(1, spawns);
        Assert.Equal(1, emitter.ActiveCount);

        // Step 0.4s in 0.02s increments: particle falls from y=0.5 under g=-10, hits y=0 around t~0.32s and bounces up.
        for (int i = 0; i < 20; i++)
        {
            emitter.Step(0.02f, onEvent);
        }

        Assert.True(collisions >= 1, "Expected at least one floor collision event.");
        Assert.Equal(1, emitter.ActiveCount);
        Assert.True(emitter.ActiveParticles[0].Position.Y >= 0f);

        // Step past lifetime (0.6s total).
        for (int i = 0; i < 15; i++)
        {
            emitter.Step(0.02f, onEvent);
        }

        Assert.Equal(0, emitter.ActiveCount);
        Assert.Equal(1, deaths);
    }

    [Fact]
    public void ParticleEmitter_SizeAndColorOverLifetime_EvaluateCurves()
    {
        var sizeCurve = new FloatCurve();
        sizeCurve.AddKey(0f, 1.0f);
        sizeCurve.AddKey(1f, 3.0f);

        var colorCurve = new Vector4Curve();
        colorCurve.AddKey(0f, new Vector4(1f, 0f, 0f, 1f));
        colorCurve.AddKey(1f, new Vector4(0f, 0f, 1f, 0f));

        var desc = new VFXEmitterDescriptor
        {
            MaxParticles = 8,
            EmissionRate = 0f,
            MinSpeed = 0f,
            MaxSpeed = 0f,
            MinLifetime = 1.0f,
            MaxLifetime = 1.0f,
            MinSize = 2.0f,
            MaxSize = 2.0f,
            Gravity = Vector3.Zero,
            SizeOverLifetime = sizeCurve,
            ColorOverLifetime = colorCurve,
        };

        var emitter = new ParticleEmitter(desc, seed: 9u);
        emitter.Emit(1);

        Assert.Equal(2.0f, emitter.ActiveParticles[0].Size, precision: 4);
        Assert.Equal(new Vector4(1f, 0f, 0f, 1f), emitter.ActiveParticles[0].Color);

        // At age = 0.5 (normalizedAge = 0.5): sizeCurve = 2.0 => size = 2.0 * 2.0 = 4.0, color = (0.5, 0, 0.5, 0.5).
        emitter.Step(0.5f);
        VFXParticle mid = emitter.ActiveParticles[0];
        Assert.Equal(4.0f, mid.Size, precision: 4);
        Assert.Equal(0.5f, mid.Color.X, precision: 4);
        Assert.Equal(0.0f, mid.Color.Y, precision: 4);
        Assert.Equal(0.5f, mid.Color.Z, precision: 4);
        Assert.Equal(0.5f, mid.Color.W, precision: 4);
    }

    [Fact]
    public void RibbonTrail_AgesPoints_AndBuildsCameraFacingTaperedMesh()
    {
        var widthCurve = new FloatCurve();
        widthCurve.AddKey(0f, 1.0f);
        widthCurve.AddKey(1f, 0.1f);

        var colorCurve = new Vector4Curve();
        colorCurve.AddKey(0f, new Vector4(1f, 1f, 1f, 1f));
        colorCurve.AddKey(1f, new Vector4(1f, 0.2f, 0f, 0f));

        var trail = new RibbonTrail(capacity: 16, lifetimeSeconds: 1.0f, baseWidth: 2.0f)
        {
            WidthOverLifetime = widthCurve,
            ColorOverLifetime = colorCurve,
        };

        trail.PushPoint(new Vector3(0f, 0f, 0f), ageSeconds: 0.8f);
        trail.PushPoint(new Vector3(1f, 0f, 0f), ageSeconds: 0.4f);
        trail.PushPoint(new Vector3(2f, 0f, 0f), ageSeconds: 0.0f);
        Assert.Equal(3, trail.PointCount);

        var vertices = new RibbonVertex[16];
        var indices = new uint[48];
        var cameraPos = new Vector3(1f, 5f, 0f);

        trail.BuildMesh(cameraPos, vertices, indices, out int vertexCount, out int indexCount);

        Assert.Equal(6, vertexCount);
        Assert.Equal(12, indexCount);

        // Oldest point (index 0, age 0.8) should be narrower and lower alpha than newest point (index 2, age 0.0).
        float oldestWidth = Vector3.Distance(vertices[0].Position, vertices[1].Position);
        float newestWidth = Vector3.Distance(vertices[4].Position, vertices[5].Position);
        Assert.True(oldestWidth < newestWidth);
        Assert.Equal(2.0f, newestWidth, precision: 4);
        Assert.True(vertices[0].Color.W < vertices[4].Color.W);

        // Normals should face the camera (+Y).
        for (int i = 0; i < vertexCount; i++)
        {
            Assert.True(Vector3.Dot(vertices[i].Normal, Vector3.UnitY) > 0.9f);
        }

        // Aging by 0.25s prunes the oldest point (0.8 + 0.25 >= 1.0), leaving 2 points.
        trail.Update(0.25f);
        Assert.Equal(2, trail.PointCount);

        // Aging by 1.0s prunes all remaining points.
        trail.Update(1.0f);
        Assert.Equal(0, trail.PointCount);
    }

        [Fact]
        public void RibbonTrail_UvTilingAndAlphaFadeFollowTrailDistanceAndAge()
        {
            var trail = new RibbonTrail(capacity: 4, lifetimeSeconds: 2f, baseWidth: 1f)
            {
                UvTileLength = 2f,
                FadeAlphaOverLifetime = true,
                BaseColor = Vector4.One
            };
            trail.PushPoint(Vector3.Zero, 0f);
            trail.PushPoint(new Vector3(2f, 0f, 0f), 1f);
            Span<RibbonVertex> vertices = stackalloc RibbonVertex[8];
            Span<uint> indices = stackalloc uint[18];
            trail.BuildMesh(new Vector3(0f, 0f, 4f), vertices, indices, out int vertexCount, out _);

            Assert.Equal(4, vertexCount);
            Assert.Equal(0f, vertices[0].Uv.X);
            Assert.Equal(1f, vertices[2].Uv.X);
            Assert.Equal(0.5f, vertices[2].Color.W, precision: 4);
        }

        [Fact]
        public void VFXScalability_CullsByRangeAndSelectsDistanceTier()
        {
            var scalability = new VFXEmitterScalability
            {
                Center = Vector3.Zero,
                Radius = 0.5f,
                MaxDrawDistance = 20f,
                LodDistances = [5f, 10f],
                EmissionRateScales = [1f, 0.5f, 0.25f],
                ParticleBudgetScales = [1f, 0.5f, 0.25f],
                RibbonSegmentSteps = [1, 2, 4]
            };

            VFXScalabilityResult middle = scalability.Evaluate(new Vector3(7f, 0f, 0f), Matrix4x4.Identity);
            Assert.True(middle.IsVisible);
            Assert.Equal(1, middle.Tier);
            Assert.Equal(0.5f, middle.ParticleBudgetScale);
            Assert.Equal(2, middle.RibbonSegmentStep);
            Assert.False(scalability.Evaluate(new Vector3(30f, 0f, 0f), Matrix4x4.Identity).IsVisible);
            scalability.Center = new Vector3(3f, 0f, 0f);
            Assert.False(scalability.Evaluate(Vector3.Zero, Matrix4x4.Identity).IsVisible);
        }

        [Fact]
        public void MeshParticleLayout_PacksTransformsMaterialAndSceneLighting()
        {
            Assert.Equal(96, Unsafe.SizeOf<VFXMeshParticleInstance>());
            var particle = new VFXParticle
            {
                Position = new Vector3(2f, 3f, 4f),
                Velocity = Vector3.UnitZ,
                Color = new Vector4(0.2f, 0.4f, 0.8f, 1f),
                Size = 2f,
                Alive = 1
            };
            Span<VFXMeshParticleInstance> instances = stackalloc VFXMeshParticleInstance[1];
            Assert.Equal(1, VFXMeshParticleLayout.Build(new[] { particle }, instances, metallic: 0.7f, roughness: 0.2f));
            Assert.Equal(2f, instances[0].World.M41, precision: 4);
            Assert.Equal(0.7f, instances[0].Metallic, precision: 4);
            Assert.Equal(0.2f, instances[0].Roughness, precision: 4);

            var scene = new RenderScene(1);
            scene.PointLights[0] = PointLight.Create(Vector3.One, 8f, new Vector3(1f, 0.5f, 0.25f), 2f);
            scene.PointLightCount = 1;
            VFXSceneLighting lighting = VFXSceneLighting.FromScene(scene);
            Assert.Equal(1, lighting.PointLightCount);
            Assert.Equal(Vector3.One, lighting.Point0.Position);
            Assert.Equal(new Vector3(2f, 1f, 0.5f), lighting.Point0.Color);
        }

        [Fact]
        public void ParticleEmitter_WarmupAndScrubReplayFromSeed()
        {
            var descriptor = new VFXEmitterDescriptor
            {
                MaxParticles = 32,
                EmissionRate = 12f,
                MinLifetime = 3f,
                MaxLifetime = 3f,
                Gravity = new Vector3(0f, -1f, 0f),
                MinSpeed = 1f,
                MaxSpeed = 2f
            };
            var warm = new ParticleEmitter(descriptor, seed: 71u);
            var replay = new ParticleEmitter(descriptor, seed: 71u);
            warm.Warmup(1f, 0.05f);
            replay.ScrubTo(1d, 0.05f);

            Assert.Equal(warm.ActiveCount, replay.ActiveCount);
            for (int i = 0; i < warm.ActiveCount; i++)
            {
                Assert.Equal(warm.ActiveParticles[i].Position, replay.ActiveParticles[i].Position);
                Assert.Equal(warm.ActiveParticles[i].Color, replay.ActiveParticles[i].Color);
            }
            replay.Reset(99u);
            replay.Warmup(1f, 0.05f);
            Assert.NotEqual(warm.ActiveParticles[0].Position, replay.ActiveParticles[0].Position);
        }

    [Fact]
    public void VFXSystem_StepsEmittersAndRibbons_AndClears()
    {
        var system = new VFXSystem();
        ParticleEmitter emitter = system.AddEmitter(new VFXEmitterDescriptor
        {
            MaxParticles = 64,
            EmissionRate = 20f,
            MinLifetime = 1f,
            MaxLifetime = 1f,
        });
        RibbonTrail ribbon = system.AddRibbon(capacity: 16, lifetimeSeconds: 0.5f);
        ribbon.PushPoint(Vector3.Zero);
        ribbon.PushPoint(Vector3.UnitX);

        Assert.Equal(1, system.EmitterCount);
        Assert.Equal(1, system.RibbonCount);

        system.Step(0.25f);
        Assert.Equal(5, emitter.ActiveCount);
        Assert.Equal(5, system.TotalActiveParticles);
        Assert.Equal(2, ribbon.PointCount);

        system.Clear();
        Assert.Equal(0, system.EmitterCount);
        Assert.Equal(0, system.RibbonCount);
        Assert.Equal(0, system.TotalActiveParticles);
    }

    [Fact]
    public void VFXSystem_OriginShiftMovesWorldParticlesEmitterAndFloorButPreservesVelocity()
    {
        var system = new VFXSystem();
        ParticleEmitter emitter = system.AddEmitter(new VFXEmitterDescriptor
        {
            MaxParticles = 4,
            EmissionRate = 0f,
            MinSpeed = 2f,
            MaxSpeed = 2f,
            MinLifetime = 10f,
            MaxLifetime = 10f,
            Gravity = Vector3.Zero,
        });
        emitter.Position = new Vector3(10f, 20f, 30f);
        emitter.EnableFloorCollision = true;
        emitter.FloorY = 5f;
        emitter.Emit(2);

        VFXParticle[] beforeShift = emitter.ActiveParticles.ToArray();
        var controller = new WorldOriginController(shiftThreshold: 1f);
        controller.RegisterListener(system);
        Assert.True(controller.TryRecenter(new Vector3(4f, -3f, 2f), out Vector3 shift));

        Assert.Equal(new Vector3(6f, 23f, 28f), emitter.Position);
        Assert.Equal(8f, emitter.FloorY);
        for (int i = 0; i < beforeShift.Length; i++)
        {
            Assert.Equal(beforeShift[i].Position + shift, emitter.ActiveParticles[i].Position);
            Assert.Equal(beforeShift[i].Velocity, emitter.ActiveParticles[i].Velocity);
        }

        emitter.Emit(1);
        VFXParticle newlySpawned = emitter.ActiveParticles[^1];
        Assert.Equal(emitter.Position, newlySpawned.Position);
    }

    [Fact]
    public void ParticleEmitter_OriginShiftLeavesLocalSpaceParticlesUnchanged()
    {
        var emitter = new ParticleEmitter(new VFXEmitterDescriptor
        {
            MaxParticles = 2,
            EmissionRate = 0f,
            WorldSpace = false,
        })
        {
            Position = new Vector3(4f, 5f, 6f),
            FloorY = 7f,
        };
        emitter.Emit(1);
        VFXParticle beforeShift = emitter.ActiveParticles[0];
        WorldOrigin origin = default;

        emitter.OnOriginShifted(new Vector3(-10f, 3f, 2f), in origin);

        Assert.Equal(new Vector3(4f, 5f, 6f), emitter.Position);
        Assert.Equal(7f, emitter.FloorY);
        Assert.Equal(beforeShift.Position, emitter.ActiveParticles[0].Position);
        Assert.Equal(beforeShift.Velocity, emitter.ActiveParticles[0].Velocity);
    }

    [Fact]
    public void VFXParticleSimShader_GeneratesBackendArtifacts_WithComputeEntryPoint()
    {
        GeneratedShaderModule module = VFXShaders.ParticleSim;
        Assert.Equal("AibouVFXParticleSim", module.Name);
        var entry = Assert.Single(module.Entries);
        Assert.Equal(new[] { ShaderLanguage.Hlsl, ShaderLanguage.Wgsl },
            module.Artifacts.Where(artifact => artifact.EntryIds.Contains(entry.AssetId))
                .Select(artifact => artifact.Language).Order());
        foreach (GeneratedShaderArtifact artifact in module.Artifacts)
        {
            Assert.False(string.IsNullOrWhiteSpace(artifact.Source));
            Assert.Contains("VFXParticleSimCS", artifact.Source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ParticleEmitterStep_AndRibbonBuildMesh_AreZeroAllocationInSteadyState()
    {
        var sizeCurve = new FloatCurve();
        sizeCurve.AddKey(0f, 0.5f);
        sizeCurve.AddKey(1f, 1.5f);

        var colorCurve = new Vector4Curve();
        colorCurve.AddKey(0f, Vector4.One);
        colorCurve.AddKey(1f, new Vector4(1f, 0.5f, 0.2f, 0f));

        var emitter = new ParticleEmitter(new VFXEmitterDescriptor
        {
            MaxParticles = 256,
            EmissionRate = 60f,
            Shape = VFXEmitterShape.Cone,
            ConeAngleRadians = MathF.PI / 6f,
            MinLifetime = 0.5f,
            MaxLifetime = 1.0f,
            Gravity = new Vector3(0f, -9.81f, 0f),
            Drag = 0.2f,
            TurbulenceStrength = 1.5f,
            SizeOverLifetime = sizeCurve,
            ColorOverLifetime = colorCurve,
            Bursts = [new VFXBurst(0.25f, 8, Cycles: 2, Interval: 0.5f)],
        }, seed: 999u)
        {
            EnableFloorCollision = true,
            FloorY = -1f,
            BounceRestitution = 0.6f,
        };

        var ribbon = new RibbonTrail(capacity: 32, lifetimeSeconds: 0.5f, baseWidth: 0.3f)
        {
            WidthOverLifetime = sizeCurve,
            ColorOverLifetime = colorCurve,
        };

        var vertices = new RibbonVertex[64];
        var indices = new uint[192];
        var cameraPos = new Vector3(0f, 4f, 6f);
        float t = 0f;

        AllocationGate.AssertZeroAllocation(() =>
        {
            t += 1f / 60f;
            emitter.Step(1f / 60f);
            ribbon.PushPoint(new Vector3(MathF.Cos(t), MathF.Sin(t), t * 0.1f));
            ribbon.Update(1f / 60f);
            ribbon.BuildMesh(cameraPos, vertices, indices, out _, out _);
        });
    }
}
