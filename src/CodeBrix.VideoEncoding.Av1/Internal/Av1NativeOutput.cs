using System;
using CodeBrix.VideoEncoding.Av1.Interop;
using CodeBrix.VideoProcessing.Core.Frames;

namespace CodeBrix.VideoEncoding.Av1.Internal;

/// <summary>
/// The checks applied at the boundary with the native library: every length and byte count the library reports
/// is checked BEFORE an array is sized or a span is built from it, every byte block it returns is checked before it
/// is used, and every plane is checked against the size the native encoder will read before its address is handed
/// over. A defect in the native shim therefore surfaces as an exception - never as a managed buffer of the wrong
/// size or a native read outside the caller's memory.
/// </summary>
internal static class Av1NativeOutput
{
    /// <summary>
    /// The largest sequence header OBU accepted from the native library. The AV1 syntax bounds the OBU at a few
    /// hundred bytes (32 operating points with every optional field present come to about 360 payload bytes); this
    /// leaves ample room while refusing a nonsense length before anything is allocated.
    /// </summary>
    public const int MaxSequenceHeaderObuLength = 4096;

    /// <summary>Checks the length the native library reports for a packet before an array of that size is created.</summary>
    /// <param name="length">The reported length.</param>
    /// <exception cref="Av1EncoderException">The length is zero or negative (a temporal unit is never empty).</exception>
    public static void CheckPacketLength(int length)
    {
        if (length > 0) return;
        throw Fault($"The native encoder described a packet of {length} bytes; a temporal unit is never empty.");
    }

    /// <summary>Checks the length the native library reports for the sequence header OBU before it is read.</summary>
    /// <param name="length">The reported length (already known not to be an error code).</param>
    /// <exception cref="Av1EncoderException">The length is zero or negative, or larger than <see cref="MaxSequenceHeaderObuLength" />.</exception>
    public static void CheckSequenceHeaderLength(int length)
    {
        if (length <= 0) throw Fault($"The native encoder reported a sequence header of {length} bytes.");
        if (length > MaxSequenceHeaderObuLength)
        {
            throw Fault(
                $"The native encoder reported a {length}-byte sequence header; an AV1 sequence header OBU is far smaller "
                + $"(at most {MaxSequenceHeaderObuLength} bytes are accepted).");
        }
    }

    /// <summary>Checks that a native copy filled exactly the number of bytes the library described beforehand.</summary>
    /// <param name="copied">The byte count the copy returned (already known not to be an error code).</param>
    /// <param name="described">The length the library reported before the copy (the destination's size).</param>
    /// <param name="what">What was copied ("packet", "sequence header"), for the message.</param>
    /// <exception cref="Av1EncoderException"><paramref name="copied" /> differs from <paramref name="described" />.</exception>
    public static void CheckCopied(int copied, int described, string what)
    {
        if (copied == described) return;
        throw Fault($"The native encoder described a {described}-byte {what} but copied {copied} bytes.");
    }

    /// <summary>
    /// Parses the sequence header OBU the native library returned, refusing anything that is not exactly one
    /// well-formed sequence header OBU.
    /// </summary>
    /// <param name="obu">The bytes as read from the library.</param>
    /// <returns>What the header says.</returns>
    /// <exception cref="Av1EncoderException">The bytes do not parse, or carry bytes after the OBU; the inner exception says why.</exception>
    public static Av1SequenceHeaderInfo ParseSequenceHeader(ReadOnlySpan<byte> obu)
    {
        try
        {
            return Av1SequenceHeaderReader.ReadObu(obu, requireExactSize: true);
        }
        catch (FormatException format)
        {
            throw new Av1EncoderException(
                $"The native encoder produced a sequence header that is not a well-formed sequence header OBU: {format.Message}",
                format);
        }
    }

    /// <summary>
    /// Checks one plane of a frame against what the native encoder reads from it: <paramref name="rows" /> rows of
    /// <paramref name="rowBytes" /> bytes, <see cref="VideoPlane.Stride" /> bytes apart.
    /// </summary>
    /// <param name="plane">The plane.</param>
    /// <param name="rowBytes">The bytes the encoder reads from each row.</param>
    /// <param name="rows">The rows the encoder reads.</param>
    /// <param name="name">The plane's name ("Y", "U", "V"), for the message.</param>
    /// <exception cref="ArgumentException">The plane is empty, narrower, shorter or smaller than that.</exception>
    /// <remarks>
    /// The Core frame factories already build planes of exactly the right size; this is the boundary's own check, so
    /// the native side can never be handed a pointer to less memory than it will read.
    /// </remarks>
    public static void CheckPlane(VideoPlane plane, int rowBytes, int rows, string name)
    {
        if (plane.IsEmpty) throw new ArgumentException($"The frame has no {name} plane.", "frame");
        if (plane.RowLength < rowBytes || plane.Stride < rowBytes || plane.Rows < rows)
        {
            throw new ArgumentException(
                $"The frame's {name} plane is {plane.RowLength} bytes x {plane.Rows} rows (stride {plane.Stride}); the encoder "
                + $"reads {rowBytes} bytes x {rows} rows.",
                "frame");
        }

        long needed = ((long)plane.Stride * (rows - 1)) + rowBytes;
        if (plane.Data.Length < needed)
        {
            throw new ArgumentException(
                $"The frame's {name} plane holds {plane.Data.Length} bytes; {rows} rows of {rowBytes} bytes at stride "
                + $"{plane.Stride} need {needed}.",
                "frame");
        }
    }

    private static Av1EncoderException Fault(string message) => new Av1EncoderException(message, Av1Result.AomFault, string.Empty);
}
