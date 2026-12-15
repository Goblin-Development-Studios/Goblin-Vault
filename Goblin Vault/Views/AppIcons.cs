using Goblin_Vault.Services;

namespace Goblin_Vault.Views;

// Lucide Static 1.57.0. Glyphs match the bundled font, not the device's fonts.
internal static class AppIcons
{
    public const string FontFamily = "Lucide";
    public const string Home = "\ue0f5";
    public const string Settings = "\ue154";
    public const string Bell = "\ue059";
    public const string Search = "\ue151";
    public const string Invitation = "\ue46c";
    public const string Group = "\ue1a4";
    public const string Announcement = "\ue235";
    public const string Activity = "\ue038";
    public const string Inbox = "\ue0f7";
    public const string Account = "\ue468";
    public const string Info = "\ue0f9";
    public const string Refresh = "\ue145";
    public const string Candles = "\ue4a8";
    public const string PriceLine = "\ue2a5";
    public const string Help = "\ue05f";
    public const string Bank = "\ue23a";
    public const string Income = "\ue204";
    public const string Expenses = "\ue5ac";
    public const string Categories = "\ue35c";
    public const string Region = "\ue0fe";
    public const string Plans = "\ue29a";
    public const string Month = "\ue2b9";
    public const string Year = "\ue60c";
    public const string Payments = "\ue304";
    public const string Savings = "\ue13a";
    public const string Add = "\ue13d";
    public const string Scan = "\ue258";
    public const string Camera = "\ue064";
    public const string Image = "\ue0f6";
    public const string Edit = "\ue1f9";
    public const string Delete = "\ue18e";
    public const string Save = "\ue14d";
    public const string Check = "\ue06c";
    public const string Close = "\ue1b2";
    public const string SignOut = "\ue10e";
    public const string Previous = "\ue06e";
    public const string Next = "\ue06f";
    public const string Undo = "\ue2a1";
    public const string History = "\ue1f5";
    public const string Eye = "\ue0ba";
    public const string EyeOff = "\ue0bb";

    public static FontImageSource Source(string glyph, Color? color = null, double size = 20) => new()
    {
        FontFamily = FontFamily, Glyph = glyph, Color = color ?? FinanceUi.Green, Size = size,
        FontAutoScalingEnabled = false
    };

    public static string? ForAction(string text)
    {
        (string Glyph, string[] Labels)[] actions = [
            (Add, ["+", "Add account", "Add physical asset", "Add recurring expense", "+ Add subscription", "Add a share", "New transfer", "+ Add expense", "+ Add payment", "+ New savings goal", "+ Add income", "+ Add fixed cost", "+ Add category", "Add savings", "Add another product", "Add missing products"]),
            (Scan, ["Scan receipt", "Read receipt again"]), (Camera, ["Take photo"]), (Image, ["Choose photo"]),
            (Edit, ["Edit", "Edit expense", "Edit goal", "Rename", "Edit optional plans", "Edit this month's income", "Edit this month's fixed costs", "Edit amount"]),
            (History, ["Edit / history", "View purchases"]), (Delete, ["Delete account", "Delete transfer", "Delete item", "Delete payment record", "Delete", "Delete expense", "Remove product"]),
            (Categories, ["Spending by product"]), (Previous, ["Back to expenses", "Back to products"]),
            (Save, ["Save", "Save change", "Save expense", "Save profile", "Save preferences", "Review & save", "Save for this month"]),
            (Check, ["Mark paid"]), (Close, ["Cancel"]), (SignOut, ["Sign out"]),
            (Previous, ["Previous month", "Previous year"]), (Next, ["Next month", "Next year"]),
            (Undo, ["Undo payment", "Undo contribution", "Restore", "Use usual income", "Use usual amount"]),
            (Income, ["Manage usual income", "Add money received"]),
            (Expenses, ["Open expenses"]),
            (Payments, ["Manage in Plans", "Manage upcoming payments", "Review payments", "View payment calendar"]),
            (Plans, ["Manage fixed costs", "Manage usual fixed costs"]), (Month, ["This month"])
        ];
        return actions.FirstOrDefault(a => a.Labels.Any(label => text == label || text == L.T(label))).Glyph;
    }
}
