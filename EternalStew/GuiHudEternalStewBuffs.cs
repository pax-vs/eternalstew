using System;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace EternalStew
{
    public class GuiHudEternalStewBuffs : HudElement
    {
        private const string WarmHudBonusAttrKey = "esStewWarmBonusC";
        private const string WarmHudExpiryAttrKey = "esStewWarmExpiryMs";
        private const string HungerHudBonusAttrKey = "esStewHungerRateBonus";
        private const string HungerHudExpiryAttrKey = "esStewHungerRateExpiryMs";
        private const string TextElementKey = "stewbuffs";
        private const int HudWidth = 240;
        private const int HudHeightSingleLine = 80;
        private const int HudExtraLineHeight = 18;

        private new readonly ICoreClientAPI capi;
        private ElementBounds hudBounds;
        private ElementBounds bgBounds;
        private ElementBounds textBounds;
        private double padX;
        private double padY;
        private double textTop;
        private string lastText;
        private long dismissedWarmExpiry;
        private long dismissedHungerExpiry;

        public GuiHudEternalStewBuffs(ICoreClientAPI capi) : base(capi)
        {
            this.capi = capi;
            SetupDialog();
        }

        public override bool Focusable => false;

        public bool HasActiveEffects()
        {
            EntityPlayer player = capi?.World?.Player?.Entity;
            if (player == null) return false;

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            float warmBonus = player.WatchedAttributes.GetFloat(WarmHudBonusAttrKey, 0f);
            long warmExpiry = player.WatchedAttributes.GetLong(WarmHudExpiryAttrKey, 0);
            bool warmActive = warmBonus > 0f && warmExpiry > nowMs;

            float hungerBonus = player.WatchedAttributes.GetFloat(HungerHudBonusAttrKey, 0f);
            long hungerExpiry = player.WatchedAttributes.GetLong(HungerHudExpiryAttrKey, 0);
            bool hungerActive = Math.Abs(hungerBonus) > 0.0001f && hungerExpiry > nowMs;

            return (warmActive && warmExpiry != dismissedWarmExpiry)
                || (hungerActive && hungerExpiry != dismissedHungerExpiry);
        }

        public void UpdateHud()
        {
            if (SingleComposer == null || !SingleComposer.Composed) return;
            string text = BuildHudText(out int lineCount);
            bool resized = UpdateBoundsForLineCount(lineCount);
            if (text == lastText && !resized) return;

            lastText = text;
            GuiElementDynamicText elem = GuiElementDynamicTextHelper.GetDynamicText(SingleComposer, TextElementKey);
            elem?.SetNewText(text, true, false, false);
            SingleComposer.ReCompose();
        }

        private void SetupDialog()
        {
            hudBounds = ElementBounds.Fixed(10, 80, HudWidth, HudHeightSingleLine);
            bgBounds = ElementBounds.Fixed(0, 0, HudWidth, HudHeightSingleLine);
            padX = GuiStyle.ElementToDialogPadding;
            padY = GuiStyle.ElementToDialogPadding;
            textTop = GuiStyle.TitleBarHeight + padY + 2;
            textBounds = ElementBounds.Fixed(padX, textTop, HudWidth - padX * 2, HudHeightSingleLine - textTop - padY);

            CairoFont titleFont = CairoFont.WhiteSmallText();
            CairoFont bodyFont = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15f);
            GuiComposer composer = capi.Gui.CreateCompo("eternalstewhud", hudBounds);
            GuiComposerHelpers.AddDialogTitleBar(
                GuiComposerHelpers.AddShadedDialogBG(composer, bgBounds, true, 3, 0.85f),
                EsLang.Get("eternalstew:hud-bonuses-title"),
                DismissCurrentEffects,
                titleFont
            );
            GuiElementDynamicTextHelper.AddDynamicText(composer, "", bodyFont, textBounds, TextElementKey);
            SingleComposer = composer.Compose(true);
        }

        private void DismissCurrentEffects()
        {
            EntityPlayer player = capi?.World?.Player?.Entity;
            if (player != null)
            {
                dismissedWarmExpiry = player.WatchedAttributes.GetLong(WarmHudExpiryAttrKey, 0);
                dismissedHungerExpiry = player.WatchedAttributes.GetLong(HungerHudExpiryAttrKey, 0);
            }
            TryClose();
        }

        private string BuildHudText(out int lineCount)
        {
            EntityPlayer player = capi?.World?.Player?.Entity;
            if (player == null)
            {
                lineCount = 0;
                return string.Empty;
            }

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            List<string> lines = new List<string>();

            float warmBonus = player.WatchedAttributes.GetFloat(WarmHudBonusAttrKey, 0f);
            long warmExpiry = player.WatchedAttributes.GetLong(WarmHudExpiryAttrKey, 0);
            if (warmExpiry > nowMs && warmBonus > 0f)
            {
                lines.Add(EsLang.FormatWarmth(warmBonus));
            }

            float hungerBonus = player.WatchedAttributes.GetFloat(HungerHudBonusAttrKey, 0f);
            long hungerExpiry = player.WatchedAttributes.GetLong(HungerHudExpiryAttrKey, 0);
            if (hungerExpiry > nowMs && Math.Abs(hungerBonus) > 0.0001f)
            {
                int remainingSec = (int)Math.Ceiling((hungerExpiry - nowMs) / 1000d);
                lines.Add(EsLang.FormatHungerRate(hungerBonus, remainingSec));
            }

            lineCount = lines.Count;
            if (lines.Count == 0) return string.Empty;

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                sb.AppendLine(lines[i]);
            }

            return sb.ToString().TrimEnd();
        }

        private bool UpdateBoundsForLineCount(int lineCount)
        {
            if (hudBounds == null || bgBounds == null || textBounds == null) return false;

            int displayLines = Math.Max(1, lineCount);
            int targetHeight = HudHeightSingleLine + (displayLines - 1) * HudExtraLineHeight;
            if (Math.Abs(hudBounds.fixedHeight - targetHeight) < 0.1) return false;

            hudBounds.fixedHeight = targetHeight;
            bgBounds.fixedHeight = targetHeight;
            textBounds.fixedHeight = targetHeight - textTop - padY;

            hudBounds.MarkDirtyRecursive();
            hudBounds.CalcWorldBounds();
            bgBounds.MarkDirtyRecursive();
            bgBounds.CalcWorldBounds();
            textBounds.MarkDirtyRecursive();
            textBounds.CalcWorldBounds();

            return true;
        }

    }
}
