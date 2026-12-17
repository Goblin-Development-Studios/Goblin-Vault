namespace Goblin_Vault.Services;

internal record InboxMessage(string Id, string Category, string Kind, long At, bool Read = false,
    string? Room = null, string? Sender = null, string? Title = null, string? Body = null, int Pictures = 0,
    string? Thumbnail = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsReleaseNote => Kind == "release";

    public string Heading => Kind switch {
        "invited" => L.T("Account invitation"), "accepted" => L.T("Invitation accepted"),
        "declined" => L.T("Invitation declined"), "removed" => L.T("Sharing stopped"),
        "changed" => L.T("Shared account activity"), _ => Title ?? L.T("App updates")
    };

    [System.Text.Json.Serialization.JsonIgnore]
    public string Description => Kind switch {
        "invited" => L.T("You were invited to manage an account together."),
        "accepted" => L.T("You can now both add and edit entries."),
        "declined" => L.T("The other person declined your invitation."),
        "removed" => L.T("You no longer share this account."),
        "changed" => L.T("An entry in your shared account changed."),
        _ => Body ?? ""
    };
}
