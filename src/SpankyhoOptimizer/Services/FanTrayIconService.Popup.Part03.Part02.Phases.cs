using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService
{

    private static void PaintHoverCardPhase(IntPtr dc, int width, int height,
        string tooltip, FanTrayState state, IntPtr headerFont, IntPtr bodyFont)
    {
            double s = width / 480d;
            int Px(double v) => (int)Math.Round(v * s);
            uint accent = HoverStatusAccent(state);
            Fill(dc, 0, 0, width, height, Rgb(24, 24, 24));
            FillRounded(dc, Px(16), Px(18), width - Px(16), height - Px(18), Px(8), Rgb(64, 64, 64));
            FillRounded(dc, Px(17), Px(19), width - Px(17), height - Px(19), Px(8), Rgb(32, 32, 32));
            _ = SetBkMode(dc, 1);

            void Text(string value, int x, int top, int right, int size, uint color,
                bool bold = false, bool centered = false)
            {
                IntPtr font = bold ? headerFont : bodyFont;
                IntPtr old = font != IntPtr.Zero ? SelectObject(dc, font) : IntPtr.Zero;
                try
                {
                    _ = SetTextColor(dc, color);
                    var rect = new TrayRect { left = Px(x), top = Px(top),
                        right = Px(right), bottom = Px(top + size) };
                    _ = DrawTextW(dc, value, -1, ref rect, DtFlags | (centered ? 1 : 0));
                }
                finally
                {
                    if (old != IntPtr.Zero) _ = SelectObject(dc, old);
                }
            }
            string[] parts = tooltip
                .Split('•', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            Text("Teplota CPU", 46, 42, 150, 24, Rgb(206, 206, 206));
            Text(FormatCpuTrayValue(parts.Length > 0 ? parts[0] : null),
                160, 42, 300, 24, Rgb(255, 255, 255), true);

            string fanText = parts.Length > 1 ? parts[1] : "RPM —";
            string[]? fanSpeeds = ParseFanRpmValues(fanText);
            Text("FAN · RPM", 318, 42, 438, 24, Rgb(206, 206, 206));
            if (fanSpeeds is { Length: >= 1 })
            {
                for (int i = 0; i < fanSpeeds.Length; i++)
                    Text(fanSpeeds[i], 318, 70 + i * 22, 438, 22,
                        Rgb(255, 255, 255), true);
            }
            else
            {
                Text("Nedostupné", 318, 70, 438, 26, Rgb(255, 255, 255));
                Text("Bez odečtu", 318, 100, 438, 22, Rgb(206, 206, 206));
            }

            string mode = parts.Length > 2 ? parts[2] : "AUTO";
            string ai = "—";
            string activity = string.Empty;
            for (int i = 3; i < parts.Length; i++)
            {
                if (ai == "—" && parts[i].StartsWith("AI ", StringComparison.OrdinalIgnoreCase))
                    ai = parts[i][3..];
                else
                    activity += (activity.Length == 0 ? string.Empty : " · ") + parts[i];
            }
            Text("Režim", 46, 78, 150, 24, Rgb(206, 206, 206));
            Text(mode, 160, 78, 300, 24, Rgb(255, 255, 255), true);
            Text("AI", 46, 114, 150, 24, Rgb(206, 206, 206));
            Text(ai, 160, 114, 300, 24, Rgb(255, 255, 255), true);
            string status = state switch
            {
                FanTrayState.Error => "Chyba",
                FanTrayState.Warning => "Varování",
                _ => "V pořádku"
            };
            if (activity.Length > 0) status += " · " + activity;
            Fill(dc, Px(44), Px(164), Px(436), Px(164) + Math.Max(1, Px(1)), Rgb(56, 56, 56));
            FillRounded(dc, Px(44), Px(180), Px(52), Px(188), Px(4), accent);
            Text(status, 64, 172, 438, 24, Rgb(238, 238, 238));
    }
}

