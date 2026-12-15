namespace Goblin_Vault.Services;

internal sealed partial class Community
{
    internal void FixtureStatements(bool visible,DateOnly today)
    {
        Rooms.Clear();
        if (visible)
        {
            key = new byte[32];
            var source = Source(null)!;
            var original = new RoomLink(RoomId(null),true,new string('b',32),true,new string('e',32),3,"");
            Rooms[original.Id] = new(original,source,new() { ["a" + new string('f',32)] = new(today,"Shared lunch",-20) });
            var joined = new RoomLink(new string('c',32),false,new string('d',32),true,new string('a',32),5,"");
            Rooms[joined.Id] = new(joined,new SharedStatement("Joint",L.Currency,100,new()),new() {
                ["a" + new string('b',32)] = new(today,"Coffee",-5) });
        }
        StatementsChanged?.Invoke(this,EventArgs.Empty);
    }
    internal void FixtureInbox()
    {
        Status = "";
        var now = DateTimeOffset.Now;
        var thumbnail = Path.Combine(AppContext.BaseDirectory,"inbox-thumbnail.jpg");
        Messages = [
            new(new string('a',32),"updates","update",now.ToUnixTimeMilliseconds(),
                Title:"Shared accounts are here",Body:"Invite someone to manage your household account.\n\nBoth of you can add purchases, correct entries and see the balance change.",
                Thumbnail:File.Exists(thumbnail) ? Convert.ToBase64String(File.ReadAllBytes(thumbnail)) : null),
            new(new string('b',32),"invites","invited",now.AddMinutes(-48).ToUnixTimeMilliseconds(),Room:new string('c',32),Sender:new string('d',32)),
            new(new string('c',32),"activity","changed",now.AddDays(-1).ToUnixTimeMilliseconds(),Room:new string('c',32)),
            new(new string('d',32),"updates","update",now.AddDays(-4).ToUnixTimeMilliseconds(),
                Title:"Plan for your next payday",Body:"Your new spending period can start when your salary arrives.")
        ];
        Changed?.Invoke(this,EventArgs.Empty);
    }
}
