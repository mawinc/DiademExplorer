using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace DiademExplorer.Windows;

/// <summary>Small drawing helpers shared by the plugin's windows.</summary>
public static class Ui
{
    public static float S => ImGuiHelpers.GlobalScale;

    /// <summary>Draws a game icon (job, item, achievement, weather...) at the given size.</summary>
    public static void GameIcon(uint iconId, float size, float alpha = 1f)
    {
        if (iconId == 0) { ImGui.Dummy(new Vector2(size)); return; }
        var wrap = Svc.Textures.GetFromGameIcon(new GameIconLookup(iconId)).GetWrapOrEmpty();
        using var a = ImRaii.PushStyle(ImGuiStyleVar.Alpha, alpha * ImGui.GetStyle().Alpha);
        ImGui.Image(wrap.Handle, new Vector2(size));
    }

    public static void FaIcon(FontAwesomeIcon icon, Vector4 color)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        ImGui.TextColored(color, icon.ToIconString());
    }

    public static Vector2 FaIconSize(FontAwesomeIcon icon)
    {
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.CalcTextSize(icon.ToIconString());
    }

    /// <summary>Section title with a thin accent rule under it.</summary>
    public static void Section(string title, FontAwesomeIcon icon)
    {
        FaIcon(icon, Theme.Accent);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Text, title);
        var p = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        ImGui.GetWindowDrawList().AddLine(p, p + new Vector2(w, 0), ImGui.GetColorU32(Theme.Border), 1);
        ImGui.Dummy(new Vector2(0, 4 * S));
    }

    /// <summary>A rounded "pill" label, e.g. RUNNING / IDLE.</summary>
    public static void Pill(string text, Vector4 color)
    {
        var pad = new Vector2(8, 2) * S;
        var size = ImGui.CalcTextSize(text) + pad * 2;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(color.WithAlpha(0.20f)), size.Y / 2);
        dl.AddRect(pos, pos + size, ImGui.GetColorU32(color.WithAlpha(0.65f)), size.Y / 2);
        dl.AddText(pos + pad, ImGui.GetColorU32(color), text);
        ImGui.Dummy(size);
    }

    /// <summary>Thin progress bar with an optional label on the right.</summary>
    public static void Bar(float fraction, Vector4 color, float height, string label = "")
    {
        var w = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var r = height / 2;
        dl.AddRectFilled(pos, pos + new Vector2(w, height), ImGui.GetColorU32(Theme.Frame), r);
        var f = Math.Clamp(fraction, 0, 1);
        if (f > 0) dl.AddRectFilled(pos, pos + new Vector2(MathF.Max(height, w * f), height), ImGui.GetColorU32(color), r);
        ImGui.Dummy(new Vector2(w, height));
        if (label.Length > 0)
        {
            var ts = ImGui.CalcTextSize(label);
            dl.AddText(pos + new Vector2(w - ts.X, -ts.Y - 2 * S), ImGui.GetColorU32(Theme.TextDim), label);
        }
    }

    /// <summary>
    /// A stat tile: icon (game icon or Font Awesome), big value, small caption. Draws inside a fixed-size child.
    /// </summary>
    public static void Tile(string id, float width, float height, uint gameIcon, FontAwesomeIcon faIcon, Vector4 accent,
                            string value, string caption, string tooltip = "")
    {
        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Panel))
        using (ImRaii.PushColor(ImGuiCol.Border, accent.WithAlpha(0.35f)))
        using (var child = ImRaii.Child(id, new Vector2(width, height), true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (child)
            {
                var iconSize = height - ImGui.GetStyle().WindowPadding.Y * 2;
                if (gameIcon != 0) GameIcon(gameIcon, iconSize);
                else
                {
                    var fs = FaIconSize(faIcon);
                    ImGui.SetCursorPosY(ImGui.GetCursorPosY() + (iconSize - fs.Y) / 2);
                    ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (iconSize - fs.X) / 2);
                    FaIcon(faIcon, accent);
                    ImGui.SameLine();
                    ImGui.SetCursorPosX(ImGui.GetStyle().WindowPadding.X + iconSize);
                }
                ImGui.SameLine();
                using (ImRaii.Group())
                {
                    ImGui.SetCursorPosY(ImGui.GetStyle().WindowPadding.Y - 1 * S);
                    ImGui.TextColored(Theme.Text, value);
                    ImGui.TextColored(Theme.TextDim, caption);
                }
            }
        }
        if (tooltip.Length > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
    }

    /// <summary>The game image drawn as a banner: cropped to the width, darkened, with a title on top.</summary>
    public static void Banner(uint imageId, float height, string title, string subtitle, Vector4 pillColor, string pill)
    {
        var w = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var dl = ImGui.GetWindowDrawList();
        var rounding = 8 * S;
        var wrap = Svc.Textures.GetFromGameIcon(new GameIconLookup(imageId)).GetWrapOrEmpty();

        // Crop the image to the banner's aspect ratio (centred), so it never stretches.
        var imgAspect = wrap.Width > 0 && wrap.Height > 0 ? (float)wrap.Width / wrap.Height : 3f;
        var boxAspect = w / height;
        Vector2 uv0 = Vector2.Zero, uv1 = Vector2.One;
        if (imgAspect > boxAspect)
        {
            var keep = boxAspect / imgAspect;
            uv0.X = (1 - keep) / 2; uv1.X = 1 - uv0.X;
        }
        else
        {
            var keep = imgAspect / boxAspect;
            uv0.Y = (1 - keep) / 2; uv1.Y = 1 - uv0.Y;
        }
        dl.AddImageRounded(wrap.Handle, pos, pos + new Vector2(w, height), uv0, uv1, 0xFFFFFFFF, rounding);

        // Darken towards the bottom-left so the text stays readable.
        dl.AddRectFilledMultiColor(pos, pos + new Vector2(w, height),
            ImGui.GetColorU32(Theme.Bg.WithAlpha(0.15f)), ImGui.GetColorU32(Theme.Bg.WithAlpha(0.05f)),
            ImGui.GetColorU32(Theme.Bg.WithAlpha(0.55f)), ImGui.GetColorU32(Theme.Bg.WithAlpha(0.92f)));
        dl.AddRect(pos, pos + new Vector2(w, height), ImGui.GetColorU32(Theme.Border), rounding);

        var pad = new Vector2(14, 10) * S;
        var font = ImGui.GetFont();
        var titleSize = ImGui.GetFontSize() * 1.6f;
        dl.AddText(font, titleSize, pos + new Vector2(pad.X, height - pad.Y - titleSize - ImGui.GetFontSize() - 2 * S),
                   ImGui.GetColorU32(Theme.Text), title);
        dl.AddText(pos + new Vector2(pad.X, height - pad.Y - ImGui.GetFontSize()), ImGui.GetColorU32(Theme.TextDim), subtitle);

        // Status pill in the top-right corner
        var pillPad = new Vector2(10, 3) * S;
        var pillSize = ImGui.CalcTextSize(pill) + pillPad * 2;
        var pillPos = pos + new Vector2(w - pillSize.X - pad.X, pad.Y);
        dl.AddRectFilled(pillPos, pillPos + pillSize, ImGui.GetColorU32(Theme.Bg.WithAlpha(0.75f)), pillSize.Y / 2);
        dl.AddRect(pillPos, pillPos + pillSize, ImGui.GetColorU32(pillColor), pillSize.Y / 2, ImDrawFlags.None, 1.5f);
        dl.AddText(pillPos + pillPad, ImGui.GetColorU32(pillColor), pill);

        ImGui.Dummy(new Vector2(w, height));
    }

    /// <summary>Hover list of the next weathers for a zone, with real-world start times.</summary>
    public static void WeatherForecastTooltip(uint territory)
    {
        using var tt = ImRaii.Tooltip();
        var line = ImGui.GetTextLineHeight();
        ImGui.TextColored(Theme.Text, "Next weather");
        ImGui.SameLine();
        ImGui.TextColored(Theme.TextFaint, $"· changes in {Duration(Data.WeatherForecast.TimeLeft)}");
        if (Data.WeatherForecast.IsInstanceWeather(territory))
            ImGui.TextColored(Theme.TextFaint, "This zone picks its own weather: umbral weather can start at any change.");
        foreach (var slot in Data.WeatherForecast.Next(territory, 5))
        {
            if (slot.Known)
            {
                GameIcon(slot.Icon, line);
                ImGui.SameLine();
                ImGui.TextColored(Theme.Text, slot.Name);
            }
            else
                ImGui.TextColored(Theme.TextFaint, "?  " + slot.Name);
            ImGui.SameLine(200 * S);
            ImGui.TextColored(Theme.TextDim, $"{slot.Start:HH:mm}  (in {Duration(slot.Start - DateTime.Now)})");
        }
    }

    public static void CenterVertically(float itemHeight, float rowHeight)
    {
        var offset = (rowHeight - itemHeight) / 2f;
        if (offset > 0) ImGui.SetCursorPosY(ImGui.GetCursorPosY() + offset);
    }

    public static string Duration(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m {t.Seconds:00}s";
}
