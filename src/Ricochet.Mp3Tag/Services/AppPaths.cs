namespace Ricochet.Mp3Tag.Services;

/// <summary>Where this app keeps its data on disk.</summary>
/// <remarks>
/// Under LocalAppData rather than beside the exe, so a Velopack update that
/// replaces the install folder never touches settings, actions or export
/// templates. <c>RICOCHET_MP3TAG_DATA</c> overrides it, which is how tests
/// and portable setups point somewhere else.
/// </remarks>
public static class AppPaths
{
    public static string Folder
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("RICOCHET_MP3TAG_DATA");
            var folder = string.IsNullOrWhiteSpace(overridden)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ricochet", "MP3TAG")
                : overridden;
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    public static string Settings => Path.Combine(Folder, "settings.json");

    public static string Actions => Sub("actions");

    public static string Export => Sub("export");

    public static string Sources => Sub("sources");

    private static string Sub(string name)
    {
        var path = Path.Combine(Folder, name);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Copies the shipped export templates into the user's export folder the
    /// first time, without overwriting templates the person has edited.
    /// </summary>
    public static void SeedTemplates()
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "Templates", "Export");
        if (!Directory.Exists(shipped)) return;
        foreach (var file in Directory.EnumerateFiles(shipped, "*.mte"))
        {
            var target = Path.Combine(Export, Path.GetFileName(file));
            if (!File.Exists(target)) File.Copy(file, target);
        }
    }
}
