using System.Text;
using Xunit;

namespace LibreWidget.Tests;

public sealed class CredentialStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "LibreWidgetTests-" + Guid.NewGuid().ToString("N"));
    private string FilePath => Path.Combine(_folder, "nested", "credentials.bin");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Saved_credentials_are_read_back()
    {
        var store = new CredentialStore(FilePath);

        store.Save(new Credentials("me@example.com", "s3cret-password"));

        Assert.Equal(new Credentials("me@example.com", "s3cret-password"), new CredentialStore(FilePath).Load());
    }

    [Fact]
    public void The_file_does_not_contain_the_password_or_the_email_in_clear()
    {
        new CredentialStore(FilePath).Save(new Credentials("me@example.com", "s3cret-password"));

        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(FilePath));
        Assert.DoesNotContain("s3cret-password", raw);
        Assert.DoesNotContain("me@example.com", raw);
    }

    [Fact]
    public void Nothing_is_loaded_when_nothing_was_saved()
    {
        Assert.Null(new CredentialStore(FilePath).Load());
    }

    [Fact]
    public void A_damaged_file_loads_as_nothing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "not encrypted");

        Assert.Null(new CredentialStore(FilePath).Load());
    }

    [Fact]
    public void Clear_removes_the_saved_credentials()
    {
        var store = new CredentialStore(FilePath);
        store.Save(new Credentials("me@example.com", "s3cret-password"));

        store.Clear();

        Assert.Null(store.Load());
    }

    [Fact]
    public void Clear_without_saved_credentials_does_nothing()
    {
        new CredentialStore(FilePath).Clear();
    }
}
