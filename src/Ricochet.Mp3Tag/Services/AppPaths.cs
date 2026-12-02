namespace Ricochet.Mp3Tag.Services;

/// <summary>Where this app keeps its data on disk.</summary>
/// <remarks>
/// Under LocalAppData rather than beside the exe, so a Velopack update that
/// replaces the install folder never touches saved servers.
/// <c>LUCIRIFT_SSH_DATA</c> overrides it, which is how tests and portable
/// setups point somewhere else.
/// </remarks>
public static class AppPaths
{
    public static string Folder
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("LUCIRIFT_SSH_DATA");
            var folder = string.IsNullOrWhiteSpace(overridden)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LuciRift", "SSH")
                : overridden;
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public static string Database => Path.Combine(Folder, "lucirift-ssh.db");
}
