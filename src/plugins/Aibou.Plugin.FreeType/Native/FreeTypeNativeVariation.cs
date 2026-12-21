namespace Aibou.Plugin.FreeType.Native;

internal sealed partial class FreeTypeNativeFace
{
    internal sealed unsafe class FreeTypeNativeVariation : IDisposable
    {
        private const int MaximumVariationAxes = 1024;
        private readonly FreeTypeNativeFace _face;
        private readonly FreeTypeNativeVariationHandle _handle;
        private readonly FreeTypeNativeAbi.VariationMasterInfo _master;
        private bool _disposed;

        internal FreeTypeNativeVariation(FreeTypeNativeFace face, FreeTypeNativeVariationHandle handle)
        {
            _face = face;
            _handle = handle;
            _master = FreeTypeNativeAbi.ReadVariationMaster(handle.DangerousGetHandle());
            if (_master.AxisCount > MaximumVariationAxes)
            {
                throw new InvalidDataException("The font declares an unreasonable number of variation axes.");
            }
        }

        internal int AxisCount => checked((int)_master.AxisCount);

        internal FreeTypeNativeAbi.VariationAxisInfo GetAxis(int index)
        {
            lock (_face._sync)
            {
                ThrowIfDisposed();
                ValidateAxisIndex(index);
                return FreeTypeNativeAbi.ReadVariationAxis(_master.Axes, index);
            }
        }

        internal string? GetAxisName(int index)
        {
            lock (_face._sync)
            {
                FreeTypeNativeAbi.VariationAxisInfo axis = GetAxis(index);
                return FreeTypeNativeAbi.ReadUtf8Name(axis.Name);
            }
        }

        internal void SetDesignCoordinates(ReadOnlySpan<long> coordinates)
        {
            lock (_face._sync)
            {
                ThrowIfDisposed();
                if (coordinates.Length != AxisCount)
                {
                    throw new ArgumentException("Provide one 16.16 coordinate for each variation axis.", nameof(coordinates));
                }

                int error;
                if (FreeTypeNativeAbi.Uses32BitLong)
                {
                    Span<int> nativeCoordinates = stackalloc int[coordinates.Length];
                    for (int i = 0; i < coordinates.Length; i++)
                    {
                        nativeCoordinates[i] = checked((int)coordinates[i]);
                    }

                    fixed (int* native = nativeCoordinates)
                    {
                        error = FreeTypeNativeApi.SetVariationCoordinates(
                            _face.GetHandle(), _master.AxisCount, native);
                    }
                }
                else
                {
                    fixed (long* native = coordinates)
                    {
                        error = FreeTypeNativeApi.SetVariationCoordinates(
                            _face.GetHandle(), _master.AxisCount, native);
                    }
                }

                FreeTypeNativeError.ThrowIfFailed(error, "variation coordinate update");
            }
        }

        internal void GetDesignCoordinates(Span<long> coordinates)
        {
            lock (_face._sync)
            {
                ThrowIfDisposed();
                if (coordinates.Length != AxisCount)
                {
                    throw new ArgumentException("Provide room for one 16.16 coordinate per variation axis.", nameof(coordinates));
                }

                int error;
                if (FreeTypeNativeAbi.Uses32BitLong)
                {
                    Span<int> nativeCoordinates = stackalloc int[coordinates.Length];
                    fixed (int* native = nativeCoordinates)
                    {
                        error = FreeTypeNativeApi.GetVariationCoordinates(
                            _face.GetHandle(), _master.AxisCount, native);
                    }
                    FreeTypeNativeError.ThrowIfFailed(error, "variation coordinate query");
                    for (int i = 0; i < coordinates.Length; i++)
                    {
                        coordinates[i] = nativeCoordinates[i];
                    }
                }
                else
                {
                    fixed (long* native = coordinates)
                    {
                        error = FreeTypeNativeApi.GetVariationCoordinates(
                            _face.GetHandle(), _master.AxisCount, native);
                    }
                    FreeTypeNativeError.ThrowIfFailed(error, "variation coordinate query");
                }
            }
        }

        private void ValidateAxisIndex(int index)
        {
            if ((uint)index >= _master.AxisCount)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        private void ThrowIfDisposed()
        {
            _face.ThrowIfDisposed();
            ObjectDisposedException.ThrowIf(_disposed || _handle.IsClosed || _handle.IsInvalid, this);
        }

        public void Dispose()
        {
            lock (_face._sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _handle.Dispose();
            }
        }
    }
}
