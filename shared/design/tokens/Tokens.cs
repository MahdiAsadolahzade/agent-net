// AgentNet 1.1.0 design tokens for WinForms. All sizes are in dips at 100% (96 DPI):
// scale with DeviceDpi / 96f when painting.
using System.Drawing;

namespace AgentNet.UI
{
    public sealed class Palette
    {
        public Color Bg, Surface, Surface2, Surface3, Border, BorderCtl, Text, Muted;
        public Color Accent, AccentHover, AccentPress, OnAccent;
        public Color Ok, OkBg, Warn, WarnBg, Bad, BadBg, Pause, PauseBg;
        public Color Focus, CodeBg, MenuBg;
        public Color Block, BlockSolid, OnBlock, Info, InfoBg, TipBg;

        static Color C(string hex) => ColorTranslator.FromHtml(hex);

        public static readonly Palette Dark = new Palette
        {
            Bg = C("#12141A"), Surface = C("#1A1D25"), Surface2 = C("#222631"), Surface3 = C("#2A2F3C"),
            Border = C("#2E3340"), BorderCtl = C("#7C849A"), Text = C("#E8EAF0"), Muted = C("#A2A9BA"),
            Accent = C("#8E8CFF"), AccentHover = C("#A4A2FF"), AccentPress = C("#7B79F0"), OnAccent = C("#10111C"),
            Ok = C("#4CC38A"), OkBg = C("#15281F"), Warn = C("#F2B04A"), WarnBg = C("#2C2312"),
            Bad = C("#FF7A7A"), BadBg = C("#2D1A1D"), Pause = C("#A3A9B8"), PauseBg = C("#23262E"),
            Focus = C("#C9C8FF"), CodeBg = C("#0E1015"), MenuBg = C("#22252E"),
            Block = C("#FF6B6B"), BlockSolid = C("#C92A2A"), OnBlock = C("#FFFFFF"),
            Info = C("#8E8CFF"), InfoBg = C("#232344"), TipBg = C("#2A2F3C")
        };

        public static readonly Palette Light = new Palette
        {
            Bg = C("#F2F3F7"), Surface = C("#FFFFFF"), Surface2 = C("#F6F7FA"), Surface3 = C("#ECEEF4"),
            Border = C("#D5D8E1"), BorderCtl = C("#7B8296"), Text = C("#1B1E27"), Muted = C("#586072"),
            Accent = C("#4F46C8"), AccentHover = C("#4339B5"), AccentPress = C("#382FA0"), OnAccent = C("#FFFFFF"),
            Ok = C("#1A7650"), OkBg = C("#E4F3EB"), Warn = C("#8F5B00"), WarnBg = C("#FBF0DA"),
            Bad = C("#B3261E"), BadBg = C("#FBE7E5"), Pause = C("#5A6275"), PauseBg = C("#E8EAF0"),
            Focus = C("#4F46C8"), CodeBg = C("#F6F7FA"), MenuBg = C("#FFFFFF"),
            Block = C("#B3261E"), BlockSolid = C("#B3261E"), OnBlock = C("#FFFFFF"),
            Info = C("#4F46C8"), InfoBg = C("#E9E7FA"), TipBg = C("#1B1E27")
        };
    }

    public static class Metrics
    {
        public const int S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 20, S6 = 24, S8 = 32, S10 = 40;
        public const int RadiusCtl = 4, RadiusCard = 8;
        public const int Row = 44, Control = 32, TitleBar = 32, StatusBar = 28;
        public const int FocusWidth = 2, FocusOffset = 2;

        // px -> pt at 96 DPI: 12px=9, 14px=10.5, 16px=12, 20px=15, 28px=21
        public static Font Ui(float px, FontStyle style = FontStyle.Regular) =>
            new Font("Segoe UI Variable Text", px * 0.75f, style, GraphicsUnit.Point);
        public static Font Mono(float px = 12) =>
            new Font("Cascadia Mono", px * 0.75f, FontStyle.Regular, GraphicsUnit.Point);
    }
}
