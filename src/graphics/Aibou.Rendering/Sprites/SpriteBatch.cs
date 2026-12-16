using System.Numerics;
using Aibou.Core.Math;
using Aibou.Rendering.UI;
using Aibou.Rhi;

namespace Aibou.Rendering.Sprites;

/// <summary>
/// Batches 2D textured sprites, solid rectangles, and bitmap-font text with optional sorting, blending,
/// sampling, and 2D transform matrices while maintaining zero steady-state managed allocations.
/// </summary>
public sealed class SpriteBatch
{
    /// <summary>
    /// Gets the default maximum number of sprites queued per frame.
    /// </summary>
    public const int DefaultMaxSprites = 16384;

    private const int MaxFlushGroups = 256;

    private readonly SpriteDrawCommand[] _commands;
    private readonly SpriteSortKey[] _sortKeys;
    private readonly UiVertex[] _vertices;
    private readonly SpriteBatchSegment[] _segments;
    private readonly SpriteFlushGroup[] _groups = new SpriteFlushGroup[MaxFlushGroups];

    private int _commandCount;
    private int _groupCount;
    private int _currentGroupStart;
    private int _sequenceCounter;
    private int _droppedSpritesThisFrame;
    private bool _inBeginEnd;
    private SpriteSortMode _activeSortMode;
    private SpriteBlend _activeBlend;
    private SpriteSampler _activeSampler;
    private bool _hasTransform;
    private bool _invertY;
    private Matrix3x2 _activeTransform;

    /// <summary>
    /// Gets the maximum number of sprites that can be queued in a single frame.
    /// </summary>
    public int MaxSprites { get; }

    /// <summary>
    /// Gets the number of sprites currently queued for the upcoming frame.
    /// </summary>
    public int QueuedSpriteCount => _commandCount;

    /// <summary>
    /// Gets the number of sprites rendered during the most recently executed frame.
    /// </summary>
    public int SpritesDrawnLastFrame { get; private set; }

    /// <summary>
    /// Gets the number of sprites dropped due to capacity overflow during the current or last frame.
    /// </summary>
    public int DroppedSpritesLastFrame { get; private set; }

    /// <summary>First palette index cycled by sprites using the batch defaults.</summary>
    public byte PaletteCycleStart { get; set; }

    /// <summary>Number of palette indices cycled by sprites using the batch defaults; zero disables cycling.</summary>
    public ushort PaletteCycleLength { get; set; } = 256;

    /// <summary>
    /// Initializes a new instance of the <see cref="SpriteBatch"/> class.
    /// </summary>
    /// <param name="maxSprites">The maximum number of sprites that may be queued per frame.</param>
    public SpriteBatch(int maxSprites = DefaultMaxSprites)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSprites);
        MaxSprites = maxSprites;
        _commands = new SpriteDrawCommand[maxSprites];
        _sortKeys = new SpriteSortKey[maxSprites];
        _vertices = new UiVertex[maxSprites * 4];
        _segments = new SpriteBatchSegment[maxSprites];
    }

    /// <summary>
    /// Begins a sprite submission batch with the specified sort mode, blend state, sampler state, and optional 2D transform matrix.
    /// </summary>
    /// <param name="sortMode">Determines how sprites within this batch are ordered prior to drawing.</param>
    /// <param name="blend">The blend state applied to sprites in this batch.</param>
    /// <param name="sampler">The sampler state applied to sprites in this batch.</param>
    /// <param name="transform">An optional 2D transform matrix applied to all sprite vertices in this batch.</param>
    public void Begin(
        SpriteSortMode sortMode = SpriteSortMode.Deferred,
        SpriteBlend blend = SpriteBlend.AlphaBlend,
        SpriteSampler sampler = SpriteSampler.LinearClamp,
        in Matrix3x2? transform = null)
    {
        if (_inBeginEnd)
        {
            throw new InvalidOperationException("SpriteBatch.Begin cannot be called again before SpriteBatch.End.");
        }

        _inBeginEnd = true;
        _activeSortMode = sortMode;
        _activeBlend = blend;
        _activeSampler = sampler;
        _currentGroupStart = _commandCount;

        if (transform.HasValue)
        {
            _hasTransform = true;
            _activeTransform = transform.Value;
            float det = _activeTransform.M11 * _activeTransform.M22 - _activeTransform.M12 * _activeTransform.M21;
            _invertY = det < 0f;
        }
        else
        {
            _hasTransform = false;
            _invertY = false;
            _activeTransform = Matrix3x2.Identity;
        }
    }

    /// <summary>
    /// Queues a textured sprite for drawing in the active batch.
    /// </summary>
    public void Draw(
        SpriteTexture texture,
        Vector2 position,
        IntRect? source = null,
        Color4? color = null,
        float rotation = 0f,
        Vector2 origin = default,
        Vector2? scale = null,
        SpriteFlip flip = SpriteFlip.None,
        float depth = 0f,
        int? paletteRow = null,
        byte? paletteIndexOffset = null,
        bool? index0Transparent = null,
        byte? paletteCycleStart = null,
        ushort? paletteCycleLength = null)
    {
        EnsureInBegin();

        Vector2 effScale = scale ?? Vector2.One;
        Color4 tint = color ?? Color4.White;

        float width;
        float height;
        Vector2 uvMin;
        Vector2 uvMax;

        if (source.HasValue)
        {
            IntRect src = source.Value;
            width = src.Width;
            height = src.Height;
            if (texture.IsValid)
            {
                float invW = 1f / texture.Width;
                float invH = 1f / texture.Height;
                uvMin = new Vector2(src.X * invW, src.Y * invH);
                uvMax = new Vector2((src.X + src.Width) * invW, (src.Y + src.Height) * invH);
            }
            else
            {
                uvMin = Vector2.Zero;
                uvMax = Vector2.One;
            }
        }
        else
        {
            width = texture.IsValid ? texture.Width : 1f;
            height = texture.IsValid ? texture.Height : 1f;
            uvMin = Vector2.Zero;
            uvMax = Vector2.One;
        }

        if ((flip & SpriteFlip.Horizontal) != 0)
        {
            (uvMin.X, uvMax.X) = (uvMax.X, uvMin.X);
        }
        if ((flip & SpriteFlip.Vertical) != 0)
        {
            (uvMin.Y, uvMax.Y) = (uvMax.Y, uvMin.Y);
        }

        EnqueueQuad(
            texture.Handle,
            position,
            new Vector2(width * effScale.X, height * effScale.Y),
            origin * effScale,
            rotation,
            uvMin,
            uvMax,
            tint,
            depth,
            texture.PaletteTexture,
            texture.IndexFormat == RhiFormat.R8_UInt,
            paletteRow ?? texture.PaletteRow,
            paletteIndexOffset ?? texture.PaletteIndexOffset,
            index0Transparent ?? texture.Index0Transparent,
            paletteCycleStart ?? texture.PaletteCycleStart ?? PaletteCycleStart,
            paletteCycleLength ?? texture.PaletteCycleLength ?? PaletteCycleLength);
    }

    /// <summary>
    /// Queues a solid colored rectangle in the active batch.
    /// </summary>
    public void DrawRect(
        Vector2 position,
        Vector2 size,
        Color4 color,
        float rotation = 0f,
        Vector2 origin = default,
        float depth = 0f)
    {
        EnsureInBegin();
        EnqueueQuad(
            RhiTextureHandle.Invalid,
            position,
            size,
            origin,
            rotation,
            Vector2.Zero,
            Vector2.One,
            color,
            depth);
    }

    /// <summary>
    /// Queues bitmap-font text from a character span without heap allocation.
    /// </summary>
    public void DrawString(
        Vector2 position,
        ReadOnlySpan<char> text,
        Color4 color,
        float scale = 1.0f,
        float depth = 0f)
    {
        EnsureInBegin();
        if (text.IsEmpty || scale <= 0f)
        {
            return;
        }

        float advance = BitmapFont8x8.GlyphSize * scale;
        float lineHeight = (BitmapFont8x8.GlyphSize + 2) * scale;
        float cursorX = position.X;
        float cursorY = position.Y;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                continue;
            }

            if (c == '\n')
            {
                cursorX = position.X;
                cursorY += lineHeight;
                continue;
            }

            if (c != ' ')
            {
                BitmapFont8x8.GetGlyphUv(c, out Vector2 uvMin, out Vector2 uvMax);
                EnqueueQuad(
                    QuadBatcher.FontTextureSentinel,
                    new Vector2(cursorX, cursorY),
                    new Vector2(advance, advance),
                    Vector2.Zero,
                    0f,
                    uvMin,
                    uvMax,
                    color,
                    depth);
            }

            cursorX += advance;
        }
    }

    /// <summary>
    /// Ends the active sprite submission batch and records its flush group for rendering.
    /// </summary>
    public void End()
    {
        if (!_inBeginEnd)
        {
            throw new InvalidOperationException("SpriteBatch.End was called without a matching SpriteBatch.Begin.");
        }

        _inBeginEnd = false;
        int count = _commandCount - _currentGroupStart;
        if (count <= 0)
        {
            return;
        }

        if (_groupCount < MaxFlushGroups)
        {
            _groups[_groupCount++] = new SpriteFlushGroup
            {
                SortMode = _activeSortMode,
                Blend = _activeBlend,
                Sampler = _activeSampler,
                StartCommand = _currentGroupStart,
                CommandCount = count
            };
        }
        else
        {
            _droppedSpritesThisFrame += count;
        }
    }

    /// <summary>
    /// Discards all queued sprites and flush groups.
    /// </summary>
    public void Clear()
    {
        _inBeginEnd = false;
        _commandCount = 0;
        _groupCount = 0;
        _currentGroupStart = 0;
        _sequenceCounter = 0;
        _droppedSpritesThisFrame = 0;
        DroppedSpritesLastFrame = 0;
    }

    internal int BuildFrameBatches(out int totalQuads, out int totalGroups)
    {
        if (_inBeginEnd)
        {
            End();
        }

        int outQuad = 0;
        int segmentCount = 0;
        totalGroups = _groupCount;

        for (int g = 0; g < _groupCount; g++)
        {
            SpriteFlushGroup group = _groups[g];
            int start = group.StartCommand;
            int count = group.CommandCount;

            if (group.SortMode is SpriteSortMode.Texture or SpriteSortMode.BackToFront or SpriteSortMode.FrontToBack)
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly SpriteDrawCommand cmd = ref _commands[start + i];
                    _sortKeys[i] = new SpriteSortKey(start + i, cmd.Texture.Value, cmd.Depth, cmd.Sequence);
                }

                _sortKeys.AsSpan(0, count).Sort(new SpriteSortKeyComparer(group.SortMode));

                for (int i = 0; i < count; i++)
                {
                    EmitQuad(_commands[_sortKeys[i].CommandIndex], group.SortMode, ref outQuad, ref segmentCount);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    EmitQuad(_commands[start + i], group.SortMode, ref outQuad, ref segmentCount);
                }
            }
        }

        totalQuads = outQuad;
        return segmentCount;
    }

    internal void Execute(
        QuadBatcher batcher,
        IRhiCommandList cmd,
        ulong frameIndex,
        RhiTextureHandle backBuffer,
        uint width,
        uint height,
        RhiFormat? targetFormat = null)
    {
        if (_inBeginEnd)
        {
            End();
        }

        if (_commandCount == 0 || _groupCount == 0 || width == 0 || height == 0)
        {
            SpritesDrawnLastFrame = 0;
            DroppedSpritesLastFrame = _droppedSpritesThisFrame;
            _droppedSpritesThisFrame = 0;
            _commandCount = 0;
            _groupCount = 0;
            _sequenceCounter = 0;
            return;
        }

        int outQuad = 0;
        for (int g = 0; g < _groupCount; g++)
        {
            SpriteFlushGroup group = _groups[g];
            int start = group.StartCommand;
            int count = group.CommandCount;

            if (group.SortMode is SpriteSortMode.Texture or SpriteSortMode.BackToFront or SpriteSortMode.FrontToBack)
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly SpriteDrawCommand draw = ref _commands[start + i];
                    _sortKeys[i] = new SpriteSortKey(start + i, draw.Texture.Value, draw.Depth, draw.Sequence);
                }

                _sortKeys.AsSpan(0, count).Sort(new SpriteSortKeyComparer(group.SortMode));

                for (int i = 0; i < count; i++)
                {
                    WriteVertices(_commands[_sortKeys[i].CommandIndex], outQuad++);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    WriteVertices(_commands[start + i], outQuad++);
                }
            }
        }

        batcher.UploadAndBindFrame(cmd, frameIndex, _vertices.AsSpan(0, outQuad * 4), backBuffer, width, height);

        uint invWBits = BitConverter.SingleToUInt32Bits(1.0f / width);
        uint invHBits = BitConverter.SingleToUInt32Bits(1.0f / height);

        int quadCursor = 0;
        for (int g = 0; g < _groupCount; g++)
        {
            SpriteFlushGroup group = _groups[g];
            int count = group.CommandCount;
            if (count <= 0)
            {
                continue;
            }

            RhiPipelineHandle pso = targetFormat.HasValue
                ? batcher.GetOrCreatePipeline(targetFormat.Value, RhiBlendDesc.FromMode(ToRhiBlendMode(group.Blend)))
                : batcher.GetOrCreatePipeline(ToRhiBlendMode(group.Blend));
            cmd.SetPipeline(pso);
            uint samplerMode = (uint)group.Sampler;

            int segStart = 0;
            int segCount = 0;

            if (group.SortMode is SpriteSortMode.Texture or SpriteSortMode.BackToFront or SpriteSortMode.FrontToBack)
            {
                int start = group.StartCommand;
                for (int i = 0; i < count; i++)
                {
                    ref readonly SpriteDrawCommand draw = ref _commands[start + i];
                    _sortKeys[i] = new SpriteSortKey(start + i, draw.Texture.Value, draw.Depth, draw.Sequence);
                }
                _sortKeys.AsSpan(0, count).Sort(new SpriteSortKeyComparer(group.SortMode));

                for (int i = 0; i < count; i++)
                {
                    ref readonly SpriteDrawCommand draw = ref _commands[_sortKeys[i].CommandIndex];
                    AppendSegment(draw.Texture, draw.PaletteTexture, draw.IntegerIndices,
                        draw.PaletteRow, draw.PaletteIndexOffset, draw.Index0Transparent,
                        draw.PaletteCycleStart, draw.PaletteCycleLength,
                        quadCursor + i, group.SortMode, ref segStart, ref segCount);
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    ref readonly SpriteDrawCommand draw = ref _commands[group.StartCommand + i];
                    AppendSegment(draw.Texture, draw.PaletteTexture, draw.IntegerIndices,
                        draw.PaletteRow, draw.PaletteIndexOffset, draw.Index0Transparent,
                        draw.PaletteCycleStart, draw.PaletteCycleLength,
                        quadCursor + i, group.SortMode, ref segStart, ref segCount);
                }
            }

            for (int s = 0; s < segCount; s++)
            {
                SpriteBatchSegment seg = _segments[s];
                if (seg.IntegerIndices)
                {
                    cmd.SetPipeline(batcher.GetOrCreatePipeline(targetFormat ?? batcher.TargetFormat,
                        RhiBlendDesc.FromMode(ToRhiBlendMode(group.Blend)), true));
                }
                else if (s > 0 && _segments[s - 1].IntegerIndices)
                {
                    cmd.SetPipeline(pso);
                }

                batcher.DrawSegment(cmd, seg.Texture, seg.PaletteTexture, seg.IntegerIndices,
                    invWBits, invHBits, samplerMode, seg.StartQuad, seg.QuadCount,
                    seg.PaletteRow, seg.PaletteIndexOffset, seg.Index0Transparent,
                    seg.PaletteCycleStart, seg.PaletteCycleLength);
            }

            quadCursor += count;
        }

        SpritesDrawnLastFrame = outQuad;
        DroppedSpritesLastFrame = _droppedSpritesThisFrame;
        _droppedSpritesThisFrame = 0;
        _commandCount = 0;
        _groupCount = 0;
        _sequenceCounter = 0;
    }

    internal ReadOnlySpan<SpriteBatchSegment> GetBuiltSegments(int count) => _segments.AsSpan(0, count);

    internal ReadOnlySpan<UiVertex> GetBuiltVertices(int quadCount) => _vertices.AsSpan(0, quadCount * 4);

    private void EmitQuad(in SpriteDrawCommand cmd, SpriteSortMode mode, ref int outQuad, ref int segmentCount)
    {
        WriteVertices(cmd, outQuad);
        if (mode != SpriteSortMode.Immediate && segmentCount > 0 && _segments[segmentCount - 1].Texture == cmd.Texture
            && _segments[segmentCount - 1].PaletteTexture == cmd.PaletteTexture
            && _segments[segmentCount - 1].IntegerIndices == cmd.IntegerIndices
            && _segments[segmentCount - 1].PaletteRow == cmd.PaletteRow
            && _segments[segmentCount - 1].PaletteIndexOffset == cmd.PaletteIndexOffset
            && _segments[segmentCount - 1].PaletteCycleStart == cmd.PaletteCycleStart
            && _segments[segmentCount - 1].PaletteCycleLength == cmd.PaletteCycleLength
            && _segments[segmentCount - 1].Index0Transparent == cmd.Index0Transparent)
        {
            _segments[segmentCount - 1].QuadCount++;
        }
        else
        {
            _segments[segmentCount++] = new SpriteBatchSegment
            {
                Texture = cmd.Texture,
                PaletteTexture = cmd.PaletteTexture,
                IntegerIndices = cmd.IntegerIndices,
                PaletteRow = cmd.PaletteRow,
                PaletteIndexOffset = cmd.PaletteIndexOffset,
                PaletteCycleStart = cmd.PaletteCycleStart,
                PaletteCycleLength = cmd.PaletteCycleLength,
                Index0Transparent = cmd.Index0Transparent,
                StartQuad = outQuad,
                QuadCount = 1
            };
        }
        outQuad++;
    }

    private void AppendSegment(RhiTextureHandle tex, RhiTextureHandle palette, bool integerIndices,
        int paletteRow, byte paletteIndexOffset, bool index0Transparent,
        byte paletteCycleStart, ushort paletteCycleLength,
        int quadIndex, SpriteSortMode mode, ref int segStart, ref int segCount)
    {
        if (mode != SpriteSortMode.Immediate && segCount > 0 && _segments[segCount - 1].Texture == tex
            && _segments[segCount - 1].PaletteTexture == palette
            && _segments[segCount - 1].IntegerIndices == integerIndices
            && _segments[segCount - 1].PaletteRow == paletteRow
            && _segments[segCount - 1].PaletteIndexOffset == paletteIndexOffset
            && _segments[segCount - 1].PaletteCycleStart == paletteCycleStart
            && _segments[segCount - 1].PaletteCycleLength == paletteCycleLength
            && _segments[segCount - 1].Index0Transparent == index0Transparent)
        {
            _segments[segCount - 1].QuadCount++;
        }
        else
        {
            _segments[segCount++] = new SpriteBatchSegment
            {
                Texture = tex,
                PaletteTexture = palette,
                IntegerIndices = integerIndices,
                PaletteRow = paletteRow,
                PaletteIndexOffset = paletteIndexOffset,
                PaletteCycleStart = paletteCycleStart,
                PaletteCycleLength = paletteCycleLength,
                Index0Transparent = index0Transparent,
                StartQuad = quadIndex,
                QuadCount = 1
            };
        }
        _ = segStart;
    }

    private void WriteVertices(in SpriteDrawCommand cmd, int quadIndex)
    {
        int v = quadIndex * 4;
        _vertices[v + 0] = cmd.V0;
        _vertices[v + 1] = cmd.V1;
        _vertices[v + 2] = cmd.V2;
        _vertices[v + 3] = cmd.V3;
    }

    private void EnqueueQuad(
        RhiTextureHandle texture,
        Vector2 position,
        Vector2 size,
        Vector2 origin,
        float rotation,
        Vector2 uvMin,
        Vector2 uvMax,
        Color4 color,
        float depth,
        RhiTextureHandle paletteTexture = default,
        bool integerIndices = false,
        int paletteRow = 0,
        byte paletteIndexOffset = 0,
        bool index0Transparent = true,
        byte paletteCycleStart = 0,
        ushort paletteCycleLength = 256)
    {
        if (_commandCount >= MaxSprites)
        {
            _droppedSpritesThisFrame++;
            return;
        }

        if (_invertY)
        {
            origin = new Vector2(origin.X, size.Y - origin.Y);
            (uvMin.Y, uvMax.Y) = (uvMax.Y, uvMin.Y);
        }

        float lx0 = -origin.X;
        float ly0 = -origin.Y;
        float lx1 = size.X - origin.X;
        float ly1 = size.Y - origin.Y;

        Vector2 p0, p1, p2, p3;
        if (rotation != 0f)
        {
            (float sin, float cos) = MathF.SinCos(rotation);
            p0 = new Vector2(position.X + lx0 * cos - ly0 * sin, position.Y + lx0 * sin + ly0 * cos);
            p1 = new Vector2(position.X + lx1 * cos - ly0 * sin, position.Y + lx1 * sin + ly0 * cos);
            p2 = new Vector2(position.X + lx1 * cos - ly1 * sin, position.Y + lx1 * sin + ly1 * cos);
            p3 = new Vector2(position.X + lx0 * cos - ly1 * sin, position.Y + lx0 * sin + ly1 * cos);
        }
        else
        {
            p0 = new Vector2(position.X + lx0, position.Y + ly0);
            p1 = new Vector2(position.X + lx1, position.Y + ly0);
            p2 = new Vector2(position.X + lx1, position.Y + ly1);
            p3 = new Vector2(position.X + lx0, position.Y + ly1);
        }

        if (_hasTransform)
        {
            p0 = Vector2.Transform(p0, _activeTransform);
            p1 = Vector2.Transform(p1, _activeTransform);
            p2 = Vector2.Transform(p2, _activeTransform);
            p3 = Vector2.Transform(p3, _activeTransform);
        }

        _commands[_commandCount++] = new SpriteDrawCommand
        {
            V0 = new UiVertex(p0, new Vector2(uvMin.X, uvMin.Y), color),
            V1 = new UiVertex(p1, new Vector2(uvMax.X, uvMin.Y), color),
            V2 = new UiVertex(p2, new Vector2(uvMax.X, uvMax.Y), color),
            V3 = new UiVertex(p3, new Vector2(uvMin.X, uvMax.Y), color),
            Texture = texture,
            PaletteTexture = paletteTexture,
            IntegerIndices = integerIndices,
            PaletteRow = paletteRow,
            PaletteIndexOffset = paletteIndexOffset,
            PaletteCycleStart = paletteCycleStart,
            PaletteCycleLength = paletteCycleLength,
            Index0Transparent = index0Transparent,
            Depth = depth,
            Sequence = _sequenceCounter++
        };
    }

    private void EnsureInBegin()
    {
        if (!_inBeginEnd)
        {
            throw new InvalidOperationException("SpriteBatch.Begin must be called before queueing draw calls.");
        }
    }

    private static RhiBlendMode ToRhiBlendMode(SpriteBlend blend) => blend switch
    {
        SpriteBlend.AlphaBlend => RhiBlendMode.AlphaBlend,
        SpriteBlend.PremultipliedAlpha => RhiBlendMode.PremultipliedAlpha,
        SpriteBlend.Additive => RhiBlendMode.Additive,
        SpriteBlend.Opaque => RhiBlendMode.Opaque,
        _ => RhiBlendMode.AlphaBlend
    };
}
