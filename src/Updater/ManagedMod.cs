namespace VscnLanguagePackUpdater;

internal sealed record ManagedMod(string Id, string Name, string AssemblyName)
{
    public static readonly ManagedMod LanguagePack = new("vscnlangpack", "中文社区汉化包", "vscnlangpackbootstrap");
    public static readonly ManagedMod Updater = new("vscnlangpackupdater", "中文社区汉化包自动更新器", "vscnlangpackupdater");

    public Uri ApiUri => new($"https://{UpdaterConstants.ModDbHost}/api/mod/{Id}");

    public string FileName(UpdaterConfig config, PackageVersion version) => this == LanguagePack
        ? config.AssetFilePrefix + version + config.AssetFileSuffix
        : $"{Name}-{version}.zip";
}
