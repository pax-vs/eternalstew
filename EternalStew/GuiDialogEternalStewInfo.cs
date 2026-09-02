using System;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace EternalStew
{
    public class GuiDialogEternalStewInfo : GuiDialogGeneric
    {
        private const int MinDialogWidth = 360;
        private const int MinDialogHeight = 80;
        private const int ExtraBottomPad = 6;
        private const string TextElementKey = "infoText";

        private readonly CairoFont bodyFont;
        private string bodyText;

        public GuiDialogEternalStewInfo(ICoreClientAPI capi, string title, string text) : base(title ?? "", capi)
        {
            bodyFont = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15f);
            bodyText = text ?? string.Empty;
            ComposeDialog();
        }

        public void SetText(string title, string text)
        {
            DialogTitle = title ?? "";
            bodyText = text ?? string.Empty;
            ComposeDialog();
        }

        private void ComposeDialog()
        {
            SingleComposer?.Dispose();

            double padX = GuiStyle.ElementToDialogPadding;
            double padY = GuiStyle.ElementToDialogPadding;
            double maxLineWidth = GetMaxLineWidth(bodyText, bodyFont);
            double dialogWidth = Math.Max(MinDialogWidth, maxLineWidth + padX * 2);
            double dialogHeight = Math.Max(MinDialogHeight, GuiStyle.TitleBarHeight + padY * 2 + 20);
            double textWidth = dialogWidth - padX * 2;

            ElementBounds bgBounds = ElementBounds.Fixed(0, 0, dialogWidth, dialogHeight);
            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog
                .WithAlignment(EnumDialogArea.CenterMiddle)
                .WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);
            ElementBounds textBounds = ElementBounds.Fixed(padX, GuiStyle.TitleBarHeight + padY, textWidth, dialogHeight - GuiStyle.TitleBarHeight - padY * 2);

            GuiComposer composer = capi.Gui.CreateCompo("eternalstewinfo", dialogBounds);
            GuiComposerHelpers.AddDialogTitleBar(
                GuiComposerHelpers.AddShadedDialogBG(composer, bgBounds, true, 5, 0.75f),
                DialogTitle,
                () => TryClose(),
                null
            ).BeginChildElements(bgBounds);

            GuiElementDynamicTextHelper.AddDynamicText(composer, bodyText, bodyFont, textBounds, TextElementKey);
            composer.EndChildElements();

            SingleComposer = composer.Compose(true);

            GuiElementDynamicText elem = GuiElementDynamicTextHelper.GetDynamicText(SingleComposer, TextElementKey);
            if (elem != null)
            {
                elem.SetNewText(bodyText, true, true);
                bgBounds.fixedHeight = textBounds.fixedY + textBounds.fixedHeight + padY + ExtraBottomPad;
                bgBounds.MarkDirtyRecursive();
                bgBounds.CalcWorldBounds();
                SingleComposer.ReCompose();
            }
        }

        private static double GetMaxLineWidth(string text, CairoFont font)
        {
            if (string.IsNullOrEmpty(text)) return 1;

            double maxWidth = 1;
            string[] lines = text.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                ElementBounds lineBounds = ElementBounds.Fixed(0, 0, 1, 1);
                font.AutoBoxSize(lines[i] ?? string.Empty, lineBounds, false);
                maxWidth = Math.Max(maxWidth, lineBounds.fixedWidth);
            }

            return maxWidth;
        }
    }
}
