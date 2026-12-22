using Aibou.Content;
using Aibou.Core.Hosting;
using Aibou.Rhi;

namespace Aibou.Rendering;

/// <summary>Registers a compiler that resolves shaders only from the active backend's packaged archive.</summary>
public static class PackagedShaderArchiveHostExtensions
{
    private const string ArchiveUri = "pak://Shaders/shaders.bin";

    /// <summary>
    /// Registers shader archive selection from the host's content provider. The active RHI device selects
    /// the required archive format when <see cref="IShaderCompiler"/> is resolved.
    /// </summary>
    /// <remarks>This is intended for packaged applications and never falls back to a development compiler.</remarks>
    public static AibouHostBuilder UsePackagedShaderArchive(this AibouHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.ReplaceSingleton<IShaderCompiler>(services =>
        {
            IContentProvider content = services.GetRequiredService<IContentProvider>();
            using Stream source = content.OpenReadAsync(ArchiveUri).GetAwaiter().GetResult();
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            return OpenForDevice(services, buffer.ToArray());
        });
    }

    /// <summary>
    /// Registers backend-specific shader archive selection for archive bytes loaded asynchronously by the host.
    /// </summary>
    /// <remarks>
    /// Use this overload when the content source is asynchronous, such as browser bundles. It never falls back
    /// to a development compiler.
    /// </remarks>
    /// <param name="builder">The host builder.</param>
    /// <param name="archiveData">The bytes at <c>Shaders/shaders.bin</c>.</param>
    /// <returns>The configured builder.</returns>
    public static AibouHostBuilder UsePackagedShaderArchive(this AibouHostBuilder builder, byte[] archiveData)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(archiveData);
        byte[] archiveCopy = archiveData.ToArray();
        return builder.ReplaceSingleton<IShaderCompiler>(services => OpenForDevice(services, archiveCopy));
    }

    private static ShaderVariantArchive OpenForDevice(IAibouServiceProvider services, byte[] archiveData)
    {
        string format = services.GetRequiredService<ShaderArchiveTarget>().Format;
        return ShaderVariantArchive.Open(format, archiveData);
    }
}
