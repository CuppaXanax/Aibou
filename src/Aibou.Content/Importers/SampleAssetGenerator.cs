using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Aibou.Content.Importers;

/// <summary>
/// Generates spec-compliant binary glTF 2.0 (.glb) PBR assets and VRM 1.0 (.vrm) humanoid
/// avatars (with VRMC_vrm, VRMC_materials_mtoon, skeletal animation, and facial expression
/// morph targets) so the reference application and test suite are 100% self-contained and
/// exercise the real binary importers.
/// </summary>
public static class SampleAssetGenerator
{
    public static byte[] GeneratePbrGltf2Glb()
    {
        // High-tessellation UV sphere for clear PBR lighting & multi-LOD demonstration
        GenerateSphere(radius: 0.75f, stacks: 16, slices: 24, out var pos, out var norm, out var uv, out var indices);

        using var bin = new MemoryStream();
        int bvPos = WriteChunkData(bin, MemoryMarshal.AsBytes(pos.AsSpan()));
        int bvNorm = WriteChunkData(bin, MemoryMarshal.AsBytes(norm.AsSpan()));
        int bvUv = WriteChunkData(bin, MemoryMarshal.AsBytes(uv.AsSpan()));
        int bvIdx = WriteChunkData(bin, MemoryMarshal.AsBytes(indices.AsSpan()));

        int posLen = pos.Length * 12;
        int normLen = norm.Length * 12;
        int uvLen = uv.Length * 8;
        int idxLen = indices.Length * 4;

        string json = $$"""
        {
          "asset": { "version": "2.0", "generator": "Aibou SampleAssetGenerator" },
          "scene": 0,
          "scenes": [{ "nodes": [0] }],
          "nodes": [{ "name": "PbrArtifact", "mesh": 0 }],
          "materials": [{
            "name": "BrushedGoldPBR",
            "pbrMetallicRoughness": {
              "baseColorFactor": [0.92, 0.74, 0.36, 1.0],
              "metallicFactor": 0.85,
              "roughnessFactor": 0.28
            }
          }],
          "meshes": [{
            "name": "PbrSphereArtifact",
            "primitives": [{
              "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2 },
              "indices": 3,
              "material": 0
            }]
          }],
          "buffers": [{ "byteLength": {{bin.Length}} }],
          "bufferViews": [
            { "buffer": 0, "byteOffset": {{bvPos}}, "byteLength": {{posLen}} },
            { "buffer": 0, "byteOffset": {{bvNorm}}, "byteLength": {{normLen}} },
            { "buffer": 0, "byteOffset": {{bvUv}}, "byteLength": {{uvLen}} },
            { "buffer": 0, "byteOffset": {{bvIdx}}, "byteLength": {{idxLen}} }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": {{pos.Length}}, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": {{norm.Length}}, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": {{uv.Length}}, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5125, "count": {{indices.Length}}, "type": "SCALAR" }
          ]
        }
        """;

        return PackGlb(json, bin.ToArray());
    }

    public static byte[] GenerateVrm1HumanoidAvatar()
    {
        // Stylized humanoid capsule/head/torso mesh with 4 bones (hips -> spine -> head, rightUpperArm)
        // plus 3 facial expression morph targets: happy (0), blink (1), aa (2)
        GenerateSphere(radius: 0.55f, stacks: 14, slices: 20, out var pos, out var norm, out var uv, out var indices);
        int vCount = pos.Length;

        var joints = new ushort[vCount * 4];
        var weights = new Vector4[vCount];
        var morphHappy = new Vector3[vCount];
        var morphBlink = new Vector3[vCount];
        var morphAa = new Vector3[vCount];

        for (int i = 0; i < vCount; i++)
        {
            float y = pos[i].Y;
            if (y > 0.2f)
            {
                joints[i * 4 + 0] = 2; // head
                weights[i] = new Vector4(1, 0, 0, 0);
                morphHappy[i] = new Vector3(0, 0.04f, 0.03f);
                morphBlink[i] = new Vector3(0, -0.02f, 0);
                morphAa[i] = new Vector3(0, -0.05f, 0.02f);
            }
            else if (pos[i].X > 0.25f)
            {
                joints[i * 4 + 0] = 3; // rightUpperArm
                weights[i] = new Vector4(1, 0, 0, 0);
            }
            else if (y > -0.15f)
            {
                joints[i * 4 + 0] = 1; // spine
                weights[i] = new Vector4(1, 0, 0, 0);
            }
            else
            {
                joints[i * 4 + 0] = 0; // hips
                weights[i] = new Vector4(1, 0, 0, 0);
            }
        }

        Matrix4x4[] invBind = [Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity, Matrix4x4.Identity];

        // 2-second animation clip: gentle head nod + arm wave + facial expressions
        float[] animTimes = [0.0f, 0.5f, 1.0f, 1.5f, 2.0f];
        Quaternion[] armRots =
        [
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.45f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.0f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.35f),
            Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.0f)
        ];
        Vector4[] armRotVec4 = armRots.Select(q => new Vector4(q.X, q.Y, q.Z, q.W)).ToArray();

        // 3 morph targets x 5 keyframes = 15 floats
        float[] exprWeights =
        [
            0.0f, 0.0f, 0.0f,
            0.9f, 0.0f, 0.4f,
            0.6f, 1.0f, 0.1f,
            0.8f, 0.0f, 0.7f,
            0.0f, 0.0f, 0.0f
        ];

        using var bin = new MemoryStream();
        int bvPos = WriteChunkData(bin, MemoryMarshal.AsBytes(pos.AsSpan()));
        int bvNorm = WriteChunkData(bin, MemoryMarshal.AsBytes(norm.AsSpan()));
        int bvUv = WriteChunkData(bin, MemoryMarshal.AsBytes(uv.AsSpan()));
        int bvIdx = WriteChunkData(bin, MemoryMarshal.AsBytes(indices.AsSpan()));
        int bvJoints = WriteChunkData(bin, MemoryMarshal.AsBytes(joints.AsSpan()));
        int bvWeights = WriteChunkData(bin, MemoryMarshal.AsBytes(weights.AsSpan()));
        int bvIbm = WriteChunkData(bin, MemoryMarshal.AsBytes(invBind.AsSpan()));
        int bvMorph0 = WriteChunkData(bin, MemoryMarshal.AsBytes(morphHappy.AsSpan()));
        int bvMorph1 = WriteChunkData(bin, MemoryMarshal.AsBytes(morphBlink.AsSpan()));
        int bvMorph2 = WriteChunkData(bin, MemoryMarshal.AsBytes(morphAa.AsSpan()));
        int bvTimes = WriteChunkData(bin, MemoryMarshal.AsBytes(animTimes.AsSpan()));
        int bvArmRot = WriteChunkData(bin, MemoryMarshal.AsBytes(armRotVec4.AsSpan()));
        int bvExprW = WriteChunkData(bin, MemoryMarshal.AsBytes(exprWeights.AsSpan()));

        string json = $$"""
        {
          "asset": { "version": "2.0", "generator": "Aibou VRM 1.0 Generator" },
          "extensionsUsed": ["VRMC_vrm", "VRMC_materials_mtoon"],
          "scene": 0,
          "scenes": [{ "nodes": [0, 4] }],
          "nodes": [
            { "name": "Hips", "children": [1] },
            { "name": "Spine", "translation": [0, 0.2, 0], "children": [2, 3] },
            { "name": "Head", "translation": [0, 0.35, 0] },
            { "name": "RightUpperArm", "translation": [0.3, 0.15, 0] },
            { "name": "AvatarMeshNode", "mesh": 0, "skin": 0 }
          ],
          "skins": [{
            "inverseBindMatrices": 6,
            "joints": [0, 1, 2, 3]
          }],
          "materials": [{
            "name": "AibouAvatarMToon",
            "pbrMetallicRoughness": {
              "baseColorFactor": [0.95, 0.86, 0.90, 1.0],
              "metallicFactor": 0.0,
              "roughnessFactor": 0.9
            },
            "extensions": {
              "VRMC_materials_mtoon": {
                "specVersion": "1.0",
                "shadeColorFactor": [0.58, 0.45, 0.68],
                "shadingShiftFactor": -0.15,
                "shadingToonyFactor": 0.88,
                "parametricRimColorFactor": [0.75, 0.90, 1.0],
                "parametricRimFresnelPowerFactor": 3.5,
                "outlineWidthFactor": 0.005
              }
            }
          }],
          "meshes": [{
            "name": "VrmHumanoidBody",
            "primitives": [{
              "attributes": { "POSITION": 0, "NORMAL": 1, "TEXCOORD_0": 2, "JOINTS_0": 4, "WEIGHTS_0": 5 },
              "indices": 3,
              "material": 0,
              "targets": [
                { "POSITION": 7 },
                { "POSITION": 8 },
                { "POSITION": 9 }
              ]
            }]
          }],
          "animations": [{
            "name": "WaveAndSmile",
            "samplers": [
              { "input": 10, "interpolation": "LINEAR", "output": 11 },
              { "input": 10, "interpolation": "LINEAR", "output": 12 }
            ],
            "channels": [
              { "sampler": 0, "target": { "node": 3, "path": "rotation" } },
              { "sampler": 1, "target": { "node": 4, "path": "weights" } }
            ]
          }],
          "extensions": {
            "VRMC_vrm": {
              "specVersion": "1.0",
              "meta": { "name": "Aibou Reference Avatar", "version": "1.0" },
              "humanoid": {
                "humanBones": {
                  "hips": { "node": 0 },
                  "spine": { "node": 1 },
                  "head": { "node": 2 },
                  "rightUpperArm": { "node": 3 }
                }
              },
              "expressions": {
                "preset": {
                  "happy": { "morphTargetBinds": [{ "node": 4, "index": 0, "weight": 1.0 }] },
                  "blink": { "morphTargetBinds": [{ "node": 4, "index": 1, "weight": 1.0 }] },
                  "aa":    { "morphTargetBinds": [{ "node": 4, "index": 2, "weight": 1.0 }] }
                }
              }
            }
          },
          "buffers": [{ "byteLength": {{bin.Length}} }],
          "bufferViews": [
            { "buffer": 0, "byteOffset": {{bvPos}}, "byteLength": {{pos.Length * 12}} },
            { "buffer": 0, "byteOffset": {{bvNorm}}, "byteLength": {{norm.Length * 12}} },
            { "buffer": 0, "byteOffset": {{bvUv}}, "byteLength": {{uv.Length * 8}} },
            { "buffer": 0, "byteOffset": {{bvIdx}}, "byteLength": {{indices.Length * 4}} },
            { "buffer": 0, "byteOffset": {{bvJoints}}, "byteLength": {{joints.Length * 2}} },
            { "buffer": 0, "byteOffset": {{bvWeights}}, "byteLength": {{weights.Length * 16}} },
            { "buffer": 0, "byteOffset": {{bvIbm}}, "byteLength": {{invBind.Length * 64}} },
            { "buffer": 0, "byteOffset": {{bvMorph0}}, "byteLength": {{morphHappy.Length * 12}} },
            { "buffer": 0, "byteOffset": {{bvMorph1}}, "byteLength": {{morphBlink.Length * 12}} },
            { "buffer": 0, "byteOffset": {{bvMorph2}}, "byteLength": {{morphAa.Length * 12}} },
            { "buffer": 0, "byteOffset": {{bvTimes}}, "byteLength": {{animTimes.Length * 4}} },
            { "buffer": 0, "byteOffset": {{bvArmRot}}, "byteLength": {{armRotVec4.Length * 16}} },
            { "buffer": 0, "byteOffset": {{bvExprW}}, "byteLength": {{exprWeights.Length * 4}} }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": {{vCount}}, "type": "VEC3" },
            { "bufferView": 1, "componentType": 5126, "count": {{vCount}}, "type": "VEC3" },
            { "bufferView": 2, "componentType": 5126, "count": {{vCount}}, "type": "VEC2" },
            { "bufferView": 3, "componentType": 5125, "count": {{indices.Length}}, "type": "SCALAR" },
            { "bufferView": 4, "componentType": 5123, "count": {{vCount}}, "type": "VEC4" },
            { "bufferView": 5, "componentType": 5126, "count": {{vCount}}, "type": "VEC4" },
            { "bufferView": 6, "componentType": 5126, "count": 4, "type": "MAT4" },
            { "bufferView": 7, "componentType": 5126, "count": {{vCount}}, "type": "VEC3" },
            { "bufferView": 8, "componentType": 5126, "count": {{vCount}}, "type": "VEC3" },
            { "bufferView": 9, "componentType": 5126, "count": {{vCount}}, "type": "VEC3" },
            { "bufferView": 10, "componentType": 5126, "count": {{animTimes.Length}}, "type": "SCALAR" },
            { "bufferView": 11, "componentType": 5126, "count": {{armRotVec4.Length}}, "type": "VEC4" },
            { "bufferView": 12, "componentType": 5126, "count": {{exprWeights.Length}}, "type": "SCALAR" }
          ]
        }
        """;

        return PackGlb(json, bin.ToArray());
    }

    private static void GenerateSphere(float radius, int stacks, int slices, out Vector3[] pos, out Vector3[] norm, out Vector2[] uv, out uint[] indices)
    {
        var pList = new List<Vector3>();
        var nList = new List<Vector3>();
        var uList = new List<Vector2>();
        var iList = new List<uint>();

        for (int y = 0; y <= stacks; y++)
        {
            float v = (float)y / stacks;
            float phi = v * MathF.PI;
            for (int x = 0; x <= slices; x++)
            {
                float u = (float)x / slices;
                float theta = u * MathF.PI * 2f;
                Vector3 n = new(MathF.Sin(phi) * MathF.Cos(theta), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(theta));
                pList.Add(n * radius);
                nList.Add(n);
                uList.Add(new Vector2(u, v));
            }
        }

        int stride = slices + 1;
        for (int y = 0; y < stacks; y++)
        {
            for (int x = 0; x < slices; x++)
            {
                uint a = (uint)(y * stride + x);
                uint b = (uint)((y + 1) * stride + x);
                uint c = (uint)((y + 1) * stride + x + 1);
                uint d = (uint)(y * stride + x + 1);
                iList.Add(a); iList.Add(b); iList.Add(d);
                iList.Add(b); iList.Add(c); iList.Add(d);
            }
        }

        pos = pList.ToArray();
        norm = nList.ToArray();
        uv = uList.ToArray();
        indices = iList.ToArray();
    }

    private static int WriteChunkData(MemoryStream bin, ReadOnlySpan<byte> data)
    {
        while ((bin.Length & 3) != 0) bin.WriteByte(0);
        int offset = (int)bin.Length;
        bin.Write(data);
        return offset;
    }

    private static byte[] PackGlb(string json, byte[] binData)
    {
        byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
        int jsonPad = (4 - (jsonBytes.Length & 3)) & 3;
        int binPad = (4 - (binData.Length & 3)) & 3;
        int totalLen = 12 + 8 + jsonBytes.Length + jsonPad + 8 + binData.Length + binPad;

        using var ms = new MemoryStream(totalLen);
        using var bw = new BinaryWriter(ms);
        bw.Write(0x46546C67u); // "glTF"
        bw.Write(2u);          // version 2
        bw.Write((uint)totalLen);

        bw.Write((uint)(jsonBytes.Length + jsonPad));
        bw.Write(0x4E4F534Au); // "JSON"
        bw.Write(jsonBytes);
        for (int i = 0; i < jsonPad; i++) bw.Write((byte)0x20);

        bw.Write((uint)(binData.Length + binPad));
        bw.Write(0x004E4942u); // "BIN\0"
        bw.Write(binData);
        for (int i = 0; i < binPad; i++) bw.Write((byte)0);

        return ms.ToArray();
    }
}
