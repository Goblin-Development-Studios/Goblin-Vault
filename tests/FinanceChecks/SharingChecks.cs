using Goblin_Vault.Services;
using System.Text.Json;
using System.Security.Cryptography;

internal static class SharingChecks
{
    public static void Run(Action<bool,string> check,Action<Action,string> throws)
    {
        var date = new DateOnly(2026,12,15);
        var shared = Guid.NewGuid();
        var other = Guid.NewGuid();
        var transfer = new MoneyMovement(date,MovementKind.Transfer,"Secret account → Joint",50,
            new CashLeg(other,-50),new CashLeg(shared,50)) { Note="private note", SourceKey="private id" };
        var source = SharedStatement.Project(shared,"Joint","CHF",120,[
            transfer, new(date,MovementKind.Salary,"Secret job",2000,new CashLeg(null,2000)),
            new(date,MovementKind.Received,"personal details",20,new CashLeg(shared,20)),
            new(date,MovementKind.Expense,"Shop",10,new CashLeg(shared,-10)) {Note="private note"}]);
        var json = JsonSerializer.Serialize(source);
        check(!json.Contains("private") && !json.Contains("Secret") && !json.Contains("personal") &&
            !json.Contains(other.ToString()) && !json.Contains(shared.ToString()),"only selected statement data leaves the vault");
        var unnamed = SharedStatement.Project(shared,"Joint","CHF",10,[
            new(date,MovementKind.Expense,"Sensitive note",10,new CashLeg(shared,-10)) {
                Purchase = new() { Description="Sensitive note" }
            }]);
        check(unnamed.Entries.Values.Single().Name == "Expense","a missing merchant cannot leak a private description");
        check(source.Entries.Count == 3 && source.Opening == 60 && source.Balance == 120,"a transfer exposes one leg and counts once");
        var id = source.Entries.Single(x => x.Value.Change == -10).Key;
        var edits = new Dictionary<string,SharedEntry?> { [id] = new(date,"Dinner",-18),["a"+Guid.NewGuid().ToString("N")] = new(date,"Refund",5) };
        check(source.Apply(edits).Balance == 117 && source.Balance == 120,"shared edits replace the amount without overwriting private records");
        edits[id] = null;
        check(source.Apply(edits).Balance == 135 && source.Apply(edits).Entries.Count == 3,"one deleted entry stays removed");
        var rows = source.Apply(edits).Activity(new(new(date,"Opening",0),60),date);
        check(rows[^1].Balance == 135 && rows.Count == 4,"bank activity includes the shared replacement exactly once");
        var follow = SharedStatement.Project(shared,"Joint","CHF",90,[transfer with {Date=date.AddDays(1)}]);
        check(follow.Entries.Single().Key == source.Entries.Single(x => x.Value.Change == 50).Key,"private date adjustment retains shared identity");
        using var rsa = RSA.Create(3072);
        var spki = rsa.ExportSubjectPublicKeyInfo();
        var code = SharingCrypto.Fingerprint(spki);
        check(SharingCrypto.Parse(SharingCrypto.Format(code)) == code,"a pasted Vault ID round trips");
        var key = RandomNumberGenerator.GetBytes(32);
        var room = SharingCrypto.Room(key,shared,"");
        check(room != SharingCrypto.Room(key,null,"") && room != SharingCrypto.Room(key,shared,"reset"),"sharing identifiers are separate per account and reset");
        throws(() => SharingCrypto.Wrap(key,spki,new string('0',32)),"reject a substituted recipient public key");
        var wrap = SharingCrypto.Wrap(key,spki,code);
        var received = rsa.Decrypt(Convert.FromBase64String(wrap),RSAEncryptionPadding.OaepSHA256);
        var envelope = SharingCrypto.Seal(source,key,room,"base");
        var encryptedEdits = SharingCrypto.Seal(edits,key,room,"edits");
        var statement = SharingCrypto.Open<SharedStatement>(envelope,received,room,"base");
        check(source.SameContents(statement) && !source.SameContents(statement.Apply(edits)),
            "a round trip preserves shared contents but changes to entries require a new projection");
        var changes = SharingCrypto.Open<Dictionary<string,SharedEntry?>>(encryptedEdits,received,room,"edits");
        check(!envelope.Contains("Joint") && statement.Apply(changes).Balance == 135,"the second editor decrypts the identical shared balance");
        throws(() => SharingCrypto.Open<SharedStatement>(envelope,received,room,"edits"),"reject a swapped encrypted statement");
        throws(() => SharingCrypto.Open<SharedStatement>(envelope,received,room+"x","base"),"a different account cannot open this statement");
    }
}
