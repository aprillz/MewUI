namespace Aprillz.MewUI.Resources;

/// <summary>
/// Decodes the encoded payload of one <see cref="ImageSource"/>, either through the process-wide
/// <see cref="ImageDecoders"/> registry or through a single known decoder.
/// </summary>
/// <remarks>
/// Kept behind virtual dispatch so a source that never carries encoded bytes does not root the registry
/// and every built-in decoder it registers.
/// </remarks>
internal abstract class EncodedImageCodec
{
    public abstract bool TryDecode(byte[] encoded, out Bgra32PixelBuffer bitmap, out ImageOrientation orientation);

    public abstract bool TryDecode(
        byte[] encoded,
        int targetPixelWidth,
        int targetPixelHeight,
        out Bgra32PixelBuffer bitmap,
        out ImageOrientation orientation);

    public abstract bool TryReadMetadata(ReadOnlySpan<byte> encoded, out ImageMetadata metadata);

    public abstract string? DetectFormatId(ReadOnlySpan<byte> encoded);
}

/// <summary>Resolves the decoder per payload from the <see cref="ImageDecoders"/> registry.</summary>
internal sealed class RegisteredImageCodec : EncodedImageCodec
{
    public static readonly RegisteredImageCodec Instance = new();

    private RegisteredImageCodec()
    {
    }

    public override bool TryDecode(byte[] encoded, out Bgra32PixelBuffer bitmap, out ImageOrientation orientation)
        => ImageDecoders.TryDecode(encoded, out bitmap, out orientation);

    public override bool TryDecode(
        byte[] encoded,
        int targetPixelWidth,
        int targetPixelHeight,
        out Bgra32PixelBuffer bitmap,
        out ImageOrientation orientation)
        => ImageDecoders.TryDecode(encoded, targetPixelWidth, targetPixelHeight, out bitmap, out orientation);

    public override bool TryReadMetadata(ReadOnlySpan<byte> encoded, out ImageMetadata metadata)
        => ImageDecoders.TryReadMetadata(encoded, out metadata);

    public override string? DetectFormatId(ReadOnlySpan<byte> encoded)
        => ImageDecoders.DetectFormatId(encoded);
}

/// <summary>Decodes with one decoder chosen by the caller, without consulting the registry.</summary>
internal sealed class SingleDecoderImageCodec : EncodedImageCodec
{
    private readonly IImageDecoder _decoder;

    public SingleDecoderImageCodec(IImageDecoder decoder)
    {
        _decoder = decoder;
    }

    public override bool TryDecode(byte[] encoded, out Bgra32PixelBuffer bitmap, out ImageOrientation orientation)
        => EncodedImageDecoding.TryDecode(_decoder, encoded, out bitmap, out orientation);

    public override bool TryDecode(
        byte[] encoded,
        int targetPixelWidth,
        int targetPixelHeight,
        out Bgra32PixelBuffer bitmap,
        out ImageOrientation orientation)
        => EncodedImageDecoding.TryDecode(
            _decoder, encoded, targetPixelWidth, targetPixelHeight, out bitmap, out orientation);

    public override bool TryReadMetadata(ReadOnlySpan<byte> encoded, out ImageMetadata metadata)
        => EncodedImageDecoding.TryReadMetadata(_decoder, encoded, out metadata);

    public override string? DetectFormatId(ReadOnlySpan<byte> encoded) => _decoder.Id;
}

/// <summary>
/// Runs one resolved decoder; shared by the registry and by <see cref="SingleDecoderImageCodec"/>.
/// </summary>
/// <remarks>
/// Lives apart from <see cref="ImageDecoders"/> so calling it does not run that type's static constructor.
/// </remarks>
internal static class EncodedImageDecoding
{
    public static bool TryDecode(
        IImageDecoder decoder,
        byte[] encoded,
        out Bgra32PixelBuffer bitmap,
        out ImageOrientation orientation)
    {
        orientation = ImageOrientation.Identity;
        bool decoded = decoder is IByteArrayImageDecoder fast
            ? fast.TryDecode(encoded, out bitmap)
            : decoder.TryDecode(encoded, out bitmap);
        if (!decoded)
        {
            DiagLog.Write($"ImageDecoders: Decode failed for '{decoder.Id}' (length={encoded.Length}).");
            return false;
        }

        orientation = decoder.ReadOrientation(encoded);
        return true;
    }

    public static bool TryDecode(
        IImageDecoder decoder,
        byte[] encoded,
        int targetPixelWidth,
        int targetPixelHeight,
        out Bgra32PixelBuffer bitmap,
        out ImageOrientation orientation)
    {
        orientation = ImageOrientation.Identity;
        bool decoded = decoder is ITargetSizeImageDecoder targetDecoder
            ? targetDecoder.TryDecode(encoded, targetPixelWidth, targetPixelHeight, out bitmap)
            : decoder is IByteArrayImageDecoder fast
                ? fast.TryDecode(encoded, out bitmap)
                : decoder.TryDecode(encoded, out bitmap);
        if (!decoded)
        {
            bitmap = default;
            return false;
        }

        if (bitmap.WidthPx > targetPixelWidth || bitmap.HeightPx > targetPixelHeight)
        {
            bitmap = Bgra32ImageResampler.FitWithin(bitmap, targetPixelWidth, targetPixelHeight);
        }
        orientation = decoder.ReadOrientation(encoded);
        return true;
    }

    public static bool TryReadMetadata(IImageDecoder decoder, ReadOnlySpan<byte> encoded, out ImageMetadata metadata)
    {
        if (decoder is IImageMetadataDecoder metadataDecoder
            && metadataDecoder.TryReadMetadata(encoded, out metadata))
        {
            return true;
        }

        metadata = default;
        return false;
    }
}
