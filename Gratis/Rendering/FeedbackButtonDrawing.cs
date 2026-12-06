using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public static class FeedbackLink {
    private const string Repository = "https://github.com/thomas-ratz/Waywind";
    public static Action<string>? Open { get; set; }
    public static Func<string>? BuildReport { get; set; }

    public static string Url() {
        var version = typeof(FeedbackLink).Assembly.GetName().Version?.ToString() ?? "unknown";
        var body = $"Waywind version: {version}\n\n**What happened?**\n\n\n**What did you expect?**\n\n\n"
            + "If it looks like a bug, `/waywind report` saves a file with details you can attach here.";
        return $"{Repository}/issues/new?body={Uri.EscapeDataString(body)}";
    }
}

public static class FeedbackButtonDrawing {
    private const string Popup = "Gratis_Feedback";
    public const string Prompt = "Reports are anonymous unless you add your Discord handle below. I'll only use it to reply about this report.";
    public const string ContactHint = "Discord handle (optional)";
    public const string ReportLabel = "Include a diagnostic report";
    private const string Idle = "Settings and technical details only, no character name or chat.";
    private static string draft = "";
    internal static string TestDraft { get => draft; set => draft = value; }
    internal static string TestContact { get => contact; set => contact = value; }
    internal static Vector4 LastPopupBounds { get; private set; }
    internal static float LastContentBottom { get; private set; }
    // Kept for the session only so a second report needs no retyping: never saved, never cleared on send.
    private static string contact = "";
    // On by default: a report without the technical details is rarely enough to find a bug. The note under the box
    // says what it holds, and the player can untick it.
    private static bool includeReport = true, sentHandled;
    private static double closeAt;
    public static Vector4 LastBounds { get; private set; }
    public static bool PopupOpen { get; private set; }

    public static void Draw() {
        LastBounds = Vector4.Zero;
        LastPopupBounds = Vector4.Zero;
        PopupOpen = false;
        var context = MapDrawContext.Current;
        if (!context.Config.IsGratis || !context.Config.ShowFeedbackButton || context.ContextMenu.CapturesInput)
            return;
        using var alpha = new ChromeVisibility.AlphaScope(true, context.Chrome.ControlsAlpha(context.Config));
        if (!alpha.Visible)
            return;
        var s = GratisTheme.ChromeScale;
        var size = new Vector2(GratisTheme.ControlHeight * s);
        var bounds = ChromeLayout.Place("feedback", size, ChromeAnchor.BottomLeft);
        if (bounds == Vector4.Zero)
            return;
        LastBounds = bounds;
        var pos = ChromeLayout.Position(bounds);
        var list = ImGui.GetWindowDrawList();
        MapWindowDrawing.DrawSurface(list, pos, pos + size, GratisTheme.Radius.Card * s);
        ImGui.SetCursorScreenPos(pos);
        if (ChromeControls.IconButton("##feedback", GratisIcons.MessageSquare, "Report a bug or send feedback on GitHub", size,
                windowBounds: MapToolbarDrawing.WindowBounds, radius: GratisTheme.Radius.Card * s)) {
            // Waywind: no feedback relay of its own, so the button opens a GitHub issue instead of the popup.
            FeedbackLink.Open?.Invoke(FeedbackLink.Url());
        }
        DrawPopup(bounds);
    }

    private static void DrawPopup(Vector4 anchor) {
        var context = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        using var style = PopupSurface.Push(PopupFaces.Chrome);
        using var font = context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        var (min, max) = ChromeLayout.PopoverBounds();
        // Roomier than the shared popup: the panel padding and the gaps between its parts are widened here.
        var padding = new Vector2(18, 16) * s;
        var spacing = 12 * s;
        var width = 380 * s;
        var wrap = width - 2 * padding.X;
        var field = 128 * s;
        var title = GratisTheme.TextSize * 1.2f * s;
        var promptHeight = ImGui.CalcTextSize(Prompt, false, wrap).Y;
        var noteHeight = ImGui.CalcTextSize(Idle, false, wrap).Y;
        var handleHeight = ImGui.GetTextLineHeight() + 10 * s;
        var height = 2 * padding.Y + title + promptHeight + field + handleHeight + ImGui.GetFrameHeight() + noteHeight
            + GratisTheme.ControlHeight * s + 7 * spacing;
        var size = Vector2.Min(new Vector2(width, MathF.Ceiling(height)), max - min);
        var x = Math.Clamp(anchor.X, min.X, MathF.Max(min.X, max.X - size.X));
        var y = Math.Clamp(anchor.Y - GratisTheme.Gap * s - size.Y, min.Y, MathF.Max(min.Y, max.Y - size.Y));
        var b = new Vector4(x, y, x + size.X, y + size.Y);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, padding);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8 * s, spacing));
        var popup = UiMotion.Popup(Popup, !ImGui.IsKeyPressed(ImGuiKey.Escape, false), new(b.X, b.Y), size,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!popup.Visible) {
            ImGui.PopStyleVar(2);
            return;
        }
        try {
            PopupOpen = popup.Interactive;
            LastPopupBounds = b;
            context.Chrome.Reveal(ImGui.GetTime());
            if (popup.Interactive)
                ImGui.SetNextFrameWantCaptureKeyboard(true);
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(1, 1, 1, .055f));
            ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(7, 5) * s);
            using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Title)?.Push())
                ImGui.TextUnformatted("Feedback");
            // The note stays visible while typing: it says when a reply is possible.
            ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Secondary);
            ImGui.PushTextWrapPos(ImGui.GetWindowWidth() - padding.X);
            ImGui.TextUnformatted(Prompt);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            var bar = UiMotion.ScrollbarBegin("##feedback-text");
            var typed = ImGui.InputTextMultiline("##feedback-text", ref draft, FeedbackSender.MaxLength,
                new Vector2(-1, field));
            UiMotion.ScrollbarEndItem(bar, typed);
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##feedback-contact", ContactHint, ref contact, FeedbackSender.MaxContact);
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
            ImGui.Checkbox(ReportLabel, ref includeReport);
            var state = FeedbackSender.State;
            var (note, colour) = state switch {
                FeedbackState.Sending => ("Sending...", GratisTheme.Secondary),
                FeedbackState.Sent => ("Sent. Thank you!", GratisTheme.Secondary),
                FeedbackState.Failed => (FeedbackSender.Error, GratisTheme.Objective),
                _ => (Idle, GratisTheme.Secondary),
            };
            ImGui.PushStyleColor(ImGuiCol.Text, colour);
            ImGui.PushTextWrapPos(ImGui.GetWindowWidth() - padding.X);
            ImGui.TextUnformatted(note);
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
            if (state == FeedbackState.Sent) {
                if (!sentHandled) {
                    sentHandled = true;
                    draft = "";
                    closeAt = ImGui.GetTime() + 1.5;
                }
                else if (ImGui.GetTime() >= closeAt)
                    ImGui.CloseCurrentPopup();
            }
            var ready = draft.Trim().Length > 0 && FeedbackSender.CanSend;
            var send = ActionButton.Draw("Send", "Send", new(ActionFaces.Send, Icon: GratisIcons.Check, Enabled: ready));
            if (!ready && state != FeedbackState.Sending)
                UnavailableDrawing.Control(UnavailableReason.Action(draft.Trim().Length == 0
                    ? UnavailableAction.EmptyFeedback : UnavailableAction.FeedbackCooldown));
            if (send && ready)
                FeedbackSender.Send(draft, includeReport ? FeedbackLink.BuildReport?.Invoke() : null, contact);
            ImGui.SameLine();
            if (ActionButton.Draw("Open on GitHub", "Open on GitHub", new(ActionFaces.Quiet)))
                FeedbackLink.Open?.Invoke(FeedbackLink.Url());
            LastContentBottom = ImGui.GetItemRectMax().Y;
        }
        finally {
            ImGui.PopStyleVar(2);
            popup.Dispose();
        }
    }
}
