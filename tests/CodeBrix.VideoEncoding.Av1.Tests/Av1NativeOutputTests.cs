using System;
using CodeBrix.VideoEncoding.Av1.Internal;
using CodeBrix.VideoEncoding.Av1.Interop;
using CodeBrix.VideoProcessing.Core.Frames;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoEncoding.Av1.Tests;

public class Av1NativeOutputTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void CheckPacketLength_refuses_an_empty_or_negative_length(int length)
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckPacketLength(length);

        //Act + Assert
        act.Should().Throw<Av1EncoderException>().Which.NativeCode.Should().Be(Av1Result.AomFault);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    public void CheckPacketLength_accepts_a_positive_length(int length)
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckPacketLength(length);

        //Act + Assert
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-6)]
    [InlineData(Av1NativeOutput.MaxSequenceHeaderObuLength + 1)]
    [InlineData(int.MaxValue)]
    public void CheckSequenceHeaderLength_refuses_a_length_no_sequence_header_has(int length)
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckSequenceHeaderLength(length);

        //Act + Assert
        act.Should().Throw<Av1EncoderException>().Which.NativeCode.Should().Be(Av1Result.AomFault);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(12)]
    [InlineData(Av1NativeOutput.MaxSequenceHeaderObuLength)]
    public void CheckSequenceHeaderLength_accepts_a_plausible_length(int length)
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckSequenceHeaderLength(length);

        //Act + Assert
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(99, 100)]
    [InlineData(101, 100)]
    [InlineData(0, 100)]
    public void CheckCopied_refuses_a_copy_of_another_size_than_described(int copied, int described)
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckCopied(copied, described, "packet");

        //Act + Assert
        act.Should().Throw<Av1EncoderException>().WithMessage($"*{described}-byte packet but copied {copied} bytes*");
    }

    [Fact]
    public void CheckCopied_accepts_the_described_size()
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckCopied(100, 100, "packet");

        //Act + Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void ParseSequenceHeader_reads_a_well_formed_obu()
    {
        //Arrange
        byte[] obu = new SequenceHeaderBuilder { Profile = 0, MaxWidth = 320, MaxHeight = 180 }.Obu();

        //Act
        Av1SequenceHeaderInfo info = Av1NativeOutput.ParseSequenceHeader(obu);

        //Assert
        info.MaxFrameWidth.Should().Be(320);
        info.MaxFrameHeight.Should().Be(180);
    }

    [Fact]
    public void ParseSequenceHeader_refuses_bytes_after_the_obu()
    {
        //Arrange
        byte[] obu = new SequenceHeaderBuilder().Obu();
        byte[] padded = new byte[obu.Length + 1];
        obu.CopyTo(padded, 0);

        //Act
        Action act = () => Av1NativeOutput.ParseSequenceHeader(padded);

        //Assert
        act.Should().Throw<Av1EncoderException>().WithInnerException<FormatException>();
    }

    [Fact]
    public void ParseSequenceHeader_refuses_a_truncated_obu()
    {
        //Arrange
        byte[] obu = new SequenceHeaderBuilder().Obu();

        //Act
        Action act = () => Av1NativeOutput.ParseSequenceHeader(obu.AsSpan(0, obu.Length - 1));

        //Assert
        act.Should().Throw<Av1EncoderException>().WithInnerException<FormatException>();
    }

    [Fact]
    public void ParseSequenceHeader_refuses_another_obu_type()
    {
        //Arrange
        byte[] obu = new SequenceHeaderBuilder().Obu();
        obu[0] = (byte)((obu[0] & 0x87) | (2 << 3));

        //Act
        Action act = () => Av1NativeOutput.ParseSequenceHeader(obu);

        //Assert
        act.Should().Throw<Av1EncoderException>().WithInnerException<FormatException>();
    }

    [Fact]
    public void ParseSequenceHeader_refuses_garbage()
    {
        //Arrange
        byte[] garbage = { 0xFF, 0xFF, 0xFF, 0xFF };

        //Act
        Action act = () => Av1NativeOutput.ParseSequenceHeader(garbage);

        //Assert
        act.Should().Throw<Av1EncoderException>();
    }

    [Fact]
    public void CheckPlane_accepts_a_plane_with_padding_and_an_unpadded_last_row()
    {
        //Arrange
        VideoPlane plane = new VideoPlane(new byte[(32 * 3) + 20], 32, 20, 4);

        //Act
        Action act = () => Av1NativeOutput.CheckPlane(plane, 20, 4, "Y");

        //Assert
        act.Should().NotThrow();
    }

    [Fact]
    public void CheckPlane_refuses_the_empty_plane()
    {
        //Arrange
        Action act = () => Av1NativeOutput.CheckPlane(default, 20, 4, "U");

        //Act + Assert
        act.Should().Throw<ArgumentException>().WithMessage("*no U plane*");
    }

    [Fact]
    public void CheckPlane_refuses_a_plane_narrower_than_the_rows_the_encoder_reads()
    {
        //Arrange
        VideoPlane plane = VideoPlane.FromArray(new byte[19 * 4], 19, 4);

        //Act
        Action act = () => Av1NativeOutput.CheckPlane(plane, 20, 4, "Y");

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage("*Y plane*reads 20 bytes x 4 rows*");
    }

    [Fact]
    public void CheckPlane_refuses_a_plane_with_fewer_rows_than_the_encoder_reads()
    {
        //Arrange
        VideoPlane plane = VideoPlane.FromArray(new byte[20 * 3], 20, 3);

        //Act
        Action act = () => Av1NativeOutput.CheckPlane(plane, 20, 4, "V");

        //Assert
        act.Should().Throw<ArgumentException>().WithMessage("*V plane*");
    }

    [Fact]
    public void CheckPlane_refuses_a_16_bit_read_of_an_8_bit_sized_plane()
    {
        //Arrange
        VideoPlane plane = VideoPlane.FromArray(new byte[20 * 4], 20, 4);

        //Act
        Action act = () => Av1NativeOutput.CheckPlane(plane, 40, 4, "Y");

        //Assert
        act.Should().Throw<ArgumentException>();
    }
}
