using Arctolite.Core.Files;

namespace Arctolite.Tests;

public class CloudFolderTests
{
    [Fact]
    public void States_from_attributes_and_placeholder_info()
    {
        var plain = FileAttributes.Archive;
        Assert.Equal(CloudState.None, CloudFolders.StateOf(plain, inCloudFolder: false));
        Assert.Equal(CloudState.Available, CloudFolders.StateOf(plain, true));
        Assert.Equal(CloudState.OnlineOnly, CloudFolders.StateOf(plain | CloudFolders.RecallOnDataAccess, true));
        Assert.Equal(CloudState.OnlineOnly, CloudFolders.StateOf(plain | CloudFolders.Offline, true));
        Assert.Equal(CloudState.AlwaysAvailable, CloudFolders.StateOf(plain | CloudFolders.Pinned, true));
        Assert.Equal(CloudState.Syncing, CloudFolders.StateOf(plain | CloudFolders.Pinned | CloudFolders.RecallOnDataAccess, true)); // downloading
        Assert.Equal(CloudState.Syncing, CloudFolders.StateOf(plain, true, pinState: 0, inSync: 0));
        Assert.Equal(CloudState.Excluded, CloudFolders.StateOf(plain, true, pinState: 3, inSync: 1));
        Assert.Equal(CloudState.AlwaysAvailable, CloudFolders.StateOf(plain, true, pinState: 1, inSync: 1));
    }

    [Fact]
    public void Pin_and_free_up_space_attributes()
    {
        var a = FileAttributes.Archive | CloudFolders.Unpinned;
        var keep = CloudFolders.WithPin(a, true);
        Assert.True(keep.HasFlag(CloudFolders.Pinned));
        Assert.False(keep.HasFlag(CloudFolders.Unpinned));
        Assert.True(keep.HasFlag(FileAttributes.Archive));
        var free = CloudFolders.WithPin(keep, false);
        Assert.True(free.HasFlag(CloudFolders.Unpinned));
        Assert.False(free.HasFlag(CloudFolders.Pinned));
    }

    [Fact]
    public void Sync_root_ids_name_their_provider()
    {
        Assert.Equal(CloudProvider.OneDrive, CloudFolders.FromSyncRootId("OneDrive!S-1-5-21-1-2-3-1001!Personal|ABCDEF").provider);
        Assert.Equal(CloudProvider.OneDriveWork, CloudFolders.FromSyncRootId("OneDrive!S-1-5-21-1-2-3-1001!Business1|x").provider);
        Assert.Equal(CloudProvider.GoogleDrive, CloudFolders.FromSyncRootId("GoogleDriveFS!S-1-5-21!a@b.com").provider);
        Assert.Equal(CloudProvider.Dropbox, CloudFolders.FromSyncRootId("Dropbox!S-1-5-21!123").provider);
        Assert.Equal(CloudProvider.ICloud, CloudFolders.FromSyncRootId("iCloudDrive!S-1!x").provider);
        Assert.Equal(("Nextcloud", CloudProvider.Other), (CloudFolders.FromSyncRootId("Nextcloud!S-1!x").name, CloudFolders.FromSyncRootId("Nextcloud!S-1!x").provider));
    }

    [Fact]
    public void Dropbox_info_json()
    {
        var list = CloudFolders.ParseDropboxInfo("""{"personal":{"path":"C:\\Users\\me\\Dropbox","host":1},"business":{"path":"C:\\Users\\me\\Dropbox (Acme)"}}""");
        Assert.Equal(new[] { "Dropbox", "Dropbox (work)" }, list.Select(f => f.Name));
        Assert.Equal(@"C:\Users\me\Dropbox (Acme)", list[1].Path);
        Assert.Empty(CloudFolders.ParseDropboxInfo("not json"));
        Assert.Empty(CloudFolders.ParseDropboxInfo("[]"));
    }

    [Fact]
    public void Merge_dedupes_and_disambiguates()
    {
        var merged = CloudFolders.Merge(new[]
        {
            new CloudFolder("OneDrive", @"C:\Users\me\OneDrive\", CloudProvider.OneDrive, false),
            new CloudFolder("OneDrive", @"C:\Users\me\OneDrive", CloudProvider.OneDrive, true),
            new CloudFolder("Dropbox", @"C:\Users\me\Dropbox", CloudProvider.Dropbox, false),
            new CloudFolder("Dropbox", @"D:\Dropbox", CloudProvider.Dropbox, false),
        });
        Assert.Equal(3, merged.Count);
        Assert.True(merged[0].SupportsPin);
        Assert.Equal(@"C:\Users\me\OneDrive", merged[0].Path);
        Assert.Equal(@"Dropbox · Dropbox", merged[1].Name);
    }

    [Fact]
    public void Root_of_a_path_is_the_deepest_cloud_folder()
    {
        var folders = new[] { new CloudFolder("OneDrive", @"C:\Users\me\OneDrive", CloudProvider.OneDrive, true), new CloudFolder("Work", @"C:\Users\me\OneDrive\Shared", CloudProvider.Other, true) };
        Assert.Equal("Work", CloudFolders.RootOf(@"C:\Users\me\OneDrive\Shared\a.txt", folders)?.Name);
        Assert.Equal("OneDrive", CloudFolders.RootOf(@"C:\Users\me\OneDrive", folders)?.Name);
        Assert.Null(CloudFolders.RootOf(@"C:\Users\me\OneDriveX\a.txt", folders));
    }
}
