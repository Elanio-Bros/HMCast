using System.Collections.Generic;
using ErsatzTV.FFmpeg.Filter;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.FFmpeg.Tests.Filter;

[TestFixture]
public class ScreenLayoutFilterTests
{
    [Test]
    public void ScreenLayoutOverlayFilter_Should_Format_In_1080p_And_480p_Same_Relative_Position()
    {
        // 1080p: posição 25% horizontal, 10% vertical
        int x1080 = (int)(0.25 * 1920); // 480
        int y1080 = (int)(0.10 * 1080); // 108
        var filter1080p = new ScreenLayoutOverlayFilter(x1080, y1080);
        filter1080p.Filter.ShouldBe("overlay=x=480:y=108");

        // 480p: mesma posição relativa (25% horizontal, 10% vertical)
        int x480 = (int)(0.25 * 640); // 160
        int y480 = (int)(0.10 * 480); // 48
        var filter480p = new ScreenLayoutOverlayFilter(x480, y480);
        filter480p.Filter.ShouldBe("overlay=x=160:y=48");

        // Validação da equivalência de proporção
        ((double)x1080 / 1920).ShouldBe((double)x480 / 640);
        ((double)y1080 / 1080).ShouldBe((double)y480 / 480);
    }

    [Test]
    public void ScreenLayoutOverlayFilter_Should_Include_Loop_Options_For_Video()
    {
        var filter = new ScreenLayoutOverlayFilter(100, 200, isVideoLoop: true);
        filter.Filter.ShouldContain("overlay=x=100:y=200:eof_action=repeat:shortest=0");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_Should_Format_Fixed_Text()
    {
        var filter = new ScreenLayoutDrawTextFilter("HMCast: Ao Vivo", 50, 100, fontSize: 32, fontColor: "yellow");
        filter.Filter.ShouldContain("drawtext=text='HMCast\\: Ao Vivo'");
        filter.Filter.ShouldContain("x=50:y=100");
        filter.Filter.ShouldContain("fontsize=32");
        filter.Filter.ShouldContain("fontcolor=yellow");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_Should_Format_Clock_Token()
    {
        var filter = new ScreenLayoutDrawTextFilter("{clock}", 1500, 50);
        filter.Filter.ShouldContain("drawtext=text='%{localtime\\:%H\\\\:%M}'");
        filter.Filter.ShouldContain("x=1500:y=50");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_Should_Include_Fade_Expression()
    {
        var filter = new ScreenLayoutDrawTextFilter("Title", 0, 0, opacity: 0.9, fadeInMs: 1500);
        filter.Filter.ShouldContain("alpha='if(lt(t,1.5)");
        filter.Filter.ShouldContain("*0.90");
    }

    [Test]
    public void ScreenLayoutRawFilter_Should_Return_Raw_Filter_String()
    {
        var raw = new ScreenLayoutRawFilter("drawtext=text='test':x=0:y=0");
        raw.Filter.ShouldBe("drawtext=text='test':x=0:y=0");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_Should_Format_FontPath_With_Windows_Drive_Letter()
    {
        var filter = new ScreenLayoutDrawTextFilter(
            "Texto de Teste",
            10,
            20,
            fontFile: @"C:\Users\x\font.ttf");

        filter.Filter.ShouldContain("fontfile='C\\:/Users/x/font.ttf'");
        filter.Filter.ShouldContain("text='Texto de Teste'");
        filter.FontFile.ShouldBe(@"C:\Users\x\font.ttf");
        filter.FontPath.ShouldBe(@"C:\Users\x\font.ttf");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_EscapeFontPath_Should_Normalize_Windows_Drive_Letter_And_Slashes()
    {
        ScreenLayoutDrawTextFilter.EscapeFontPath(@"C:\Users\x\font.ttf")
            .ShouldBe(@"C\:/Users/x/font.ttf");

        ScreenLayoutDrawTextFilter.EscapeFontPath(@"D:\Fonts\Arial Black.ttf")
            .ShouldBe(@"D\:/Fonts/Arial Black.ttf");

        ScreenLayoutDrawTextFilter.EscapeFontPath(@"C:/Windows/Fonts/arial.ttf")
            .ShouldBe(@"C\:/Windows/Fonts/arial.ttf");

        ScreenLayoutDrawTextFilter.EscapeFontPath(@"C\:/Users/x/font.ttf")
            .ShouldBe(@"C\:/Users/x/font.ttf");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_EscapeFontPath_Should_Preserve_Relative_And_Unix_Paths()
    {
        ScreenLayoutDrawTextFilter.EscapeFontPath("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf")
            .ShouldBe("/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf");

        ScreenLayoutDrawTextFilter.EscapeFontPath(@"fonts\custom\arial.ttf")
            .ShouldBe("fonts/custom/arial.ttf");

        ScreenLayoutDrawTextFilter.EscapeFontPath("arial.ttf")
            .ShouldBe("arial.ttf");
    }

    [Test]
    public void ScreenLayoutDrawTextFilter_Should_Omit_FontFile_When_Null_Or_Empty()
    {
        var filterNull = new ScreenLayoutDrawTextFilter("Title", 0, 0, fontFile: null);
        filterNull.Filter.ShouldNotContain("fontfile=");

        var filterEmpty = new ScreenLayoutDrawTextFilter("Title", 0, 0, fontFile: string.Empty);
        filterEmpty.Filter.ShouldNotContain("fontfile=");

        var filterWhitespace = new ScreenLayoutDrawTextFilter("Title", 0, 0, fontFile: "   ");
        filterWhitespace.Filter.ShouldNotContain("fontfile=");
    }
}
