export const FORMAT_MAP: Readonly<Record<number, GPUTextureFormat | null>> = {
    0: null,
    1: 'rgba8unorm',
    2: 'rgba8unorm-srgb',
    3: 'bgra8unorm',
    4: 'rgba16float',
    5: 'rg16float',
    6: 'rgba32float',
    7: 'r32float',
    8: 'depth32float',
    9: 'depth24plus-stencil8',
    10: 'r16uint',
    11: 'r32uint',
    12: 'r8unorm',
    13: 'r8uint',
    14: 'depth16unorm',
    15: 'bc4-r-unorm',
    16: 'bc5-rg-unorm',
    17: 'bc7-rgba-unorm',
    18: 'bc7-rgba-unorm-srgb',
    19: 'etc2-rgba8unorm',
    20: 'astc-4x4-unorm',
};

export const COMPARE_MAP = ['never', 'less', 'equal', 'less-equal', 'greater', 'not-equal', 'greater-equal', 'always'] as const;
export const STENCIL_OP_MAP = ['keep', 'zero', 'replace', 'increment-clamp', 'decrement-clamp', 'invert', 'increment-wrap', 'decrement-wrap'] as const;
export const CULL_MAP = ['none', 'front', 'back'] as const;
export const TOPOLOGY_MAP = ['triangle-list', 'line-list'] as const;
export const VERTEX_FORMAT_MAP = ['float32x2', 'float32x3', 'float32x4', 'uint32x4', 'unorm8x4', 'unorm16x2'] as const;
export const BLEND_FACTOR_MAP = [
    'zero',
    'one',
    'src',
    'one-minus-src',
    'src-alpha',
    'one-minus-src-alpha',
    'dst',
    'one-minus-dst',
    'dst-alpha',
    'one-minus-dst-alpha',
    'constant',
    'one-minus-constant',
] as const;
export const BLEND_OP_MAP = ['add', 'subtract', 'reverse-subtract', 'min', 'max'] as const;
export const SAMPLE_TYPE_MAP = [null, 'float', 'unfilterable-float', 'depth', 'sint', 'uint'] as const;


export const SAMPLER_TYPE_MAP = [null, 'filtering', 'non-filtering', 'comparison'] as const;
