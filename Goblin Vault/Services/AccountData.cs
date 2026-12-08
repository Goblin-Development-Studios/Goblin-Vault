using System.Security.Cryptography;
using System.Text;

namespace Goblin_Vault.Services;

// Each authenticated account owns both its files and its in-memory services.
public static class AccountData
{
    private static readonly Dictionary<Type, object> Services = new();
    public static string UserId { get; private set; } = "";
    internal static string? Generation { get; private set; }
    public static string DirectoryPath { get; private set; } = Path.Combine(FileSystem.AppDataDirectory, "signed-out");
    public static string PathFor(string userId, string appData) => Path.Combine(appData, "accounts",
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(userId))));

    public static void Select(string userId)
    {
        UserId = userId;
        Generation = null;
        DirectoryPath = string.IsNullOrEmpty(userId) ? Path.Combine(FileSystem.AppDataDirectory, "signed-out")
            : PathFor(userId, FileSystem.AppDataDirectory);
        Services.Clear();
        if (userId.Length > 0 && File.Exists(DirectoryPath + ".generation"))
        {
            var original = DirectoryPath;
            Generation = ValidGeneration(File.ReadAllText(original + ".generation"));
            DirectoryPath = original + "." + Generation;
            // Repeat cleanup on startup if Android closed the app after switching generations.
            if (Directory.Exists(original)) Directory.Delete(original, true);
            foreach (var path in Directory.EnumerateDirectories(Path.GetDirectoryName(original)!, Path.GetFileName(original) + ".*"))
                if (path != DirectoryPath && Guid.TryParseExact(Path.GetFileName(path)[(Path.GetFileName(original).Length + 1)..], "N", out _))
                    Directory.Delete(path, true);
        }
        Directory.CreateDirectory(DirectoryPath);
    }

    internal static string ValidGeneration(string value) =>
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty && value == id.ToString("N")
            ? value : throw new InvalidDataException("Invalid vault reset identifier.");

    internal static void AdoptGeneration(string uid, string generation)
    {
        if (uid.Length == 0 || uid != UserId) throw new InvalidOperationException();
        var marker = PathFor(uid, FileSystem.AppDataDirectory) + ".generation";
        File.WriteAllText(marker + ".tmp", ValidGeneration(generation));
        File.Move(marker + ".tmp", marker, true);
    }

    public static T Get<T>(Func<T> create) where T : class
    {
        if (!Services.TryGetValue(typeof(T), out var service)) Services[typeof(T)] = service = create();
        return (T)service;
    }
}
