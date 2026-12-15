using System.Security;

namespace Arctolite.Core.Notifications;

/// <summary>
/// The "package with external location" (sparse package) that gives Arctolite.exe package identity, which Windows'
/// <c>UserNotificationListener</c> (reading other apps' notifications, e.g. Phone Link's) requires together with the
/// <c>userNotificationListener</c> capability and the user's consent in Windows' own prompt.
/// <para>
/// How it fits together (Microsoft Learn, "Grant package identity by packaging with external location"):
/// 1. this AppxManifest.xml (identity + capability, <c>uap10:AllowExternalContent</c>, AppListEntry none);
/// 2. MakeAppx pack /nv → an .msix, signed by a certificate the PC trusts (or, on Windows 11, unsigned with the special
///    OID publisher and installed with -AllowUnsigned — test use only, needs admin);
/// 3. the exe's side-by-side manifest carries a matching <c>&lt;msix&gt;</c> element (<see cref="AppManifestElement"/>);
/// 4. registered per user with PackageManager.AddPackageByUriAsync(msix, ExternalLocationUri = the exe's folder).
/// Without step 3 and 4 the exe runs exactly as before (no identity).
/// </para>
/// </summary>
public static class IdentityPackage
{
    public const string PackageName = "Arctolite.Identity";
    public const string ApplicationId = "Arctolite";
    public const string SignedPublisher = "CN=Arctolite";
    /// <summary>Windows 11's marker for an unsigned package (it can never collide with a signed identity).</summary>
    public const string UnsignedPublisher = "CN=Arctolite, OID.2.25.311729368913984317654407730594956997722=1";
    /// <summary>The file Arctolite looks for beside Arctolite.exe to register (built and signed outside Arctolite).</summary>
    public const string MsixFileName = "Arctolite.Identity.msix";

    /// <summary>"3.11.0" → "3.11.0.0" (MSIX wants four numbers, each ≤ 65535).</summary>
    public static string PackageVersion(string version)
    {
        var nums = (version ?? "").Split('-', '+')[0].Split('.').Select(p => int.TryParse(p, out var n) ? Math.Clamp(n, 0, 65535) : 0).Take(4).ToList();
        while (nums.Count < 4) nums.Add(0);
        return string.Join('.', nums);
    }

    /// <summary>The identity package's AppxManifest.xml.</summary>
    public static string Manifest(string version, string exeName = "Arctolite.exe", bool unsigned = false, string? publisher = null)
    {
        string pub = Esc(publisher ?? (unsigned ? UnsignedPublisher : SignedPublisher));
        return $"""
<?xml version="1.0" encoding="utf-8"?>
<Package IgnorableNamespaces="uap uap3 uap10 rescap"
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3"
  xmlns:uap10="http://schemas.microsoft.com/appx/manifest/uap/windows10/10"
  xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities">
  <Identity Name="{PackageName}" Publisher="{pub}" Version="{PackageVersion(version)}" ProcessorArchitecture="neutral" />
  <Properties>
    <DisplayName>Arctolite</DisplayName>
    <PublisherDisplayName>Arctolite</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
    <uap10:AllowExternalContent>true</uap10:AllowExternalContent>
  </Properties>
  <Resources>
    <Resource Language="en-us" />
  </Resources>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
  </Dependencies>
  <Capabilities>
    <rescap:Capability Name="runFullTrust" />
    <rescap:Capability Name="unvirtualizedResources" />
    <uap3:Capability Name="userNotificationListener" />
  </Capabilities>
  <Applications>
    <Application Id="{ApplicationId}" Executable="{Esc(exeName)}" uap10:TrustLevel="mediumIL" uap10:RuntimeBehavior="win32App">
      <uap:VisualElements AppListEntry="none" DisplayName="Arctolite" Description="Arctolite notifications" BackgroundColor="transparent" Square150x150Logo="Assets\Square150x150Logo.png" Square44x44Logo="Assets\Square44x44Logo.png" />
    </Application>
  </Applications>
</Package>
""";
    }

    /// <summary>The element Arctolite.exe's app.manifest needs (inside &lt;assembly&gt;) to take the identity.</summary>
    public static string AppManifestElement(bool unsigned = false, string? publisher = null) =>
        $"<msix xmlns=\"urn:schemas-microsoft-com:msix.v1\" publisher=\"{Esc(publisher ?? (unsigned ? UnsignedPublisher : SignedPublisher))}\" packageName=\"{PackageName}\" applicationId=\"{ApplicationId}\" />";

    static string Esc(string s) => SecurityElement.Escape(s) ?? "";
}

/// <summary>Where the "Show Windows notifications in Arctolite" set-up stands (what Settings says and offers).</summary>
public enum MirrorStage
{
    /// <summary>The user hasn't opted in.</summary>
    Off = 0,
    /// <summary>Opted in, but Arctolite.exe has no package identity (needs the identity package; see the guide).</summary>
    NeedsIdentity = 1,
    /// <summary>Identity present; Windows' permission prompt not answered yet.</summary>
    NeedsPermission = 2,
    /// <summary>The user said no in Windows (only Windows Settings › Privacy › Notifications can change it).</summary>
    Denied = 3,
    /// <summary>Reading Windows notifications.</summary>
    Running = 4,
}

public static class MirrorRules
{
    /// <summary>The stage from the opt-in, whether the process has identity, and the listener's access status (0 unspecified, 1 allowed, 2 denied).</summary>
    public static MirrorStage Stage(bool optedIn, bool hasIdentity, int access) =>
        !optedIn ? MirrorStage.Off
        : !hasIdentity ? MirrorStage.NeedsIdentity
        : access == 1 ? MirrorStage.Running
        : access == 2 ? MirrorStage.Denied
        : MirrorStage.NeedsPermission;

    /// <summary>Arctolite's own notifications (Arctolite.* AppUserModelIDs) aren't mirrored back into the hub.</summary>
    public static bool IsOwn(string aumid) =>
        aumid.StartsWith("Arctolite", StringComparison.OrdinalIgnoreCase) || aumid.StartsWith(IdentityPackage.PackageName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Phone Link's notifications (texts, calls, phone apps) — Microsoft.YourPhone_… — get the Messages look.</summary>
    public static bool IsPhoneLink(string aumid) => aumid.StartsWith("Microsoft.YourPhone", StringComparison.OrdinalIgnoreCase);
}
