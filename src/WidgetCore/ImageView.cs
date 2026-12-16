using System.Buffers.Binary;
using System.Drawing;

namespace WidgetCore;

public sealed record ImageView(double Zoom, double CenterX = 0.5, double CenterY = 0.5)
{
    public const int MaxSourceDimension = 4096;

    internal void Validate()
    {
        if (Zoom is not (>= 1 and <= 16) || CenterX is not (>= 0 and <= 1) || CenterY is not (>= 0 and <= 1))
            throw new InvalidDataException("Use imageView.zoom from 1 to 16 and centerX and centerY from 0 to 1.");
    }

    internal static void ValidateSample(ReadOnlySpan<byte> png)
    {
        // The PNG header gives the source size without decoding pixels in the portable validator.
        if (png.Length < 24 || !png.Slice(12, 4).SequenceEqual("IHDR"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(png[16..]) is not (> 0 and <= MaxSourceDimension) ||
            BinaryPrimitives.ReadUInt32BigEndian(png[20..]) is not (> 0 and <= MaxSourceDimension))
            throw new InvalidDataException($"Zoom requires a PNG sample up to {MaxSourceDimension} pixels on each side.");
    }

    public Rectangle SourceRectangle(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Validate();

        // Slide the whole crop at an edge rather than clipping it or padding the image.
        (int Start, int Length) Axis(int pixels, double center)
        {
            int length = Math.Max(1, (int)Math.Round(pixels / Zoom, MidpointRounding.AwayFromZero));
            int start = (int)Math.Round(pixels * center - length / 2d, MidpointRounding.AwayFromZero);
            return (Math.Clamp(start, 0, pixels - length), length);
        }

        var x = Axis(width, CenterX);
        var y = Axis(height, CenterY);
        return new Rectangle(x.Start, y.Start, x.Length, y.Length);
    }
}
