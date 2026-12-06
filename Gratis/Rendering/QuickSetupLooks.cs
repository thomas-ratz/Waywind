using System;
using System.Collections.Generic;
using System.Text.Json;
using Gratis.Data;
using Gratis.Windows;

namespace Gratis.Rendering;

/// <summary>A built-in look: a code-built profile plus the numbers its card swatch draws from.</summary>
public sealed record QuickSetupLook(string Name, string Blurb, string Data, ProfileData Profile, float Radius,
    bool Glass, bool Classic);

public static class QuickSetupLooks {
    public const int Vanilla = 0, Glass = 1, Classic = 2;
    // Every setting a look may change. Applying one resets these first, so looks never stack and the rest is untouched.
    private static readonly string[] Owned = ["VisualStyle", "FlatCornerRadius", "GlassEnabled", "GlassBlur",
        "AccentColor", "FramePreset", "NeutralFrame", "MapColour.Preset", "MapColour.Brightness",
        "MapColour.Contrast", "MapColour.Saturation", "MapColour.HueShift", "MapColour.Tint", "MapColour.TintStrength",
        "MapColour.GradientEnabled", "MapColour.Shadow", "MapColour.Mid", "MapColour.Highlight"];
    private static QuickSetupLook[]? built;
    private static SettingsEntry[]? ownedEntries;

    /// <summary>The settings a look owns, so a step can snapshot and put back exactly those and nothing else.</summary>
    public static SettingsEntry[] OwnedEntries => ownedEntries ??= Array.ConvertAll(Owned, path =>
        Array.Find(SettingsLayout.Entries, e => e.Path == path)
        ?? throw new InvalidOperationException("Unknown look setting " + path));

    public static IReadOnlyList<QuickSetupLook> All => built ??= Build();

    private static QuickSetupLook[] Build() {
        var defaults = new SystemConfig();
        var accent = defaults.AccentColor;
        var glass = new Dictionary<string, JsonElement> {
            ["FlatCornerRadius"] = Element(48f),
            ["GlassEnabled"] = Element(true),
            ["GlassBlur"] = Element(true),
            ["AccentColor"] = Element(new[] { accent.X, accent.Y, accent.Z, accent.W }),
            ["FramePreset"] = Element((int)FramePreset.Hairline),
            ["NeutralFrame"] = Element(true),
            // The recolour from the author's own setup: near-black shadows, mid grey and high contrast.
            ["MapColour.Preset"] = Element((int)MapColourPreset.Custom),
            ["MapColour.Brightness"] = Element(-.99f),
            ["MapColour.Contrast"] = Element(3f),
            ["MapColour.Saturation"] = Element(1.03f),
            ["MapColour.Shadow"] = Element(new[] { .0711744f, .0711744f, .0711744f }),
            ["MapColour.Mid"] = Element(new[] { .284698f, .284698f, .284698f }),
        };
        return [
            Make("Default", "Light rounding and the map's original colours.", new(),
                defaults.FlatCornerRadius, defaults.GlassEnabled, false),
            Make("Waywind glass", "Rounder, frosted panels and a dark map.", glass, 48, true,
                false),
            Make("Classic", "Mappy's layout. Place search, teleports and the quest log are not available.",
                new() { ["VisualStyle"] = Element(1) }, defaults.MapRounding, false, true),
        ];
    }

    private static JsonElement Element<T>(T value) => JsonSerializer.SerializeToElement(value);

    private static QuickSetupLook Make(string name, string blurb, Dictionary<string, JsonElement> values, float radius,
        bool glass, bool classic) {
        var data = ProfileCodec.Encode(name, values);
        return ProfileCodec.TryDecode(data, out var profile, out _)
            ? new(name, blurb, data, profile!, radius, glass, classic)
            : throw new InvalidOperationException("Built-in look " + name + " does not decode.");
    }

    /// <summary>Which look the current settings match. A custom corner radius counts as Default.</summary>
    public static int Current(SystemConfig config) => !config.IsGratis ? Classic
        : MathF.Abs(config.FlatCornerRadius - 48) < 1 ? Glass : Vanilla;

    /// <summary>Applies a look through the profile codec, keeping every setting the looks do not own.</summary>
    public static int Apply(SystemConfig config, int index) {
        var look = All[index];
        var merged = ProfileCodec.Capture(config);
        foreach (var key in Owned)
            merged.Remove(key);
        foreach (var pair in look.Profile.Values)
            merged[pair.Key] = pair.Value;
        return ProfileCodec.Apply(config, new(look.Name, merged));
    }
}
