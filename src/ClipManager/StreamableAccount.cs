using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using ClipManager.Core;
using ClipManager.Core.Discord;
using ClipManager.Core.Streamable;
using ClipManager.Editor;

namespace ClipManager;

/// <summary>Anmeldung bei Streamable: verschlüsselt merken, vergessen, danach fragen.</summary>
internal static class StreamableAccount
{
    private static readonly Lazy<StreamableClient> LazyClient = new(() => new StreamableClient(DiscordSender.CreateClient()));

    public static StreamableClient Client => LazyClient.Value;

    /// <summary>Gemerkte Anmeldung, null wenn keine da ist oder sie sich nicht entschlüsseln lässt (z.B. Einstellungen von einem anderen PC).</summary>
    public static StreamableLogin? Login
    {
        get
        {
            if (string.IsNullOrEmpty(App.Settings.StreamableLoginProtected))
            {
                return null;
            }

            try
            {
                var bytes = ProtectedData.Unprotect(
                    Convert.FromBase64String(App.Settings.StreamableLoginProtected), null, DataProtectionScope.CurrentUser);
                return JsonSerializer.Deserialize<string[]>(bytes) is [var user, var password] ? new StreamableLogin(user, password) : null;
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException or JsonException)
            {
                return null;
            }
        }
    }

    public static void Remember(StreamableLogin login)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new[] { login.User, login.Password });
        App.Settings.StreamableLoginProtected = Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        DiscordChannels.Save();
    }

    public static void Forget()
    {
        App.Settings.StreamableLoginProtected = null;
        DiscordChannels.Save();
    }

    /// <summary>Fenster zum Anmelden. Null bei Abbrechen.</summary>
    public static StreamableLogin? SignIn(Window? owner) =>
        new StreamableLoginWindow { Owner = owner }.ShowDialog() == true ? Login : null;

    public static void Open(Uri link)
    {
        try
        {
            Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error("Browser ließ sich nicht öffnen", ex);
        }
    }
}
