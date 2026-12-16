using Microsoft.Data.Sqlite;
using System.IO;
using System.Text;
using Xunit;

namespace ClipHive.Tests.Integration;

public class HistoryCleanupTests
{
    private static string ReadShared(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullClear_RemovesDatabaseAndWalCopies(bool blockCheckpoint)
    {
        var path = Path.GetTempFileName();
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 1 }.ToString();
        try
        {
            using var store = new StorageService(new EncryptionHelper(new byte[32]), cs);
            await store.AddAsync("synthetic database record");
            using var db = new SqliteConnection(cs);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT ciphertext FROM clipboard_items";
            var first = (string)cmd.ExecuteScalar()!;
            cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE)";
            cmd.ExecuteNonQuery();
            Assert.Contains(first, ReadShared(path));
            await store.AddAsync("synthetic log record");
            cmd.CommandText = "SELECT ciphertext FROM clipboard_items ORDER BY id DESC LIMIT 1";
            var second = (string)cmd.ExecuteScalar()!;
            Assert.Contains(second, ReadShared(path + "-wal"));
            if (blockCheckpoint)
            {
                using var snapshot = cmd.ExecuteReader();
                Assert.True(snapshot.Read());
                await Assert.ThrowsAsync<HistoryCleanupException>(() => store.DeleteAllAsync(false));
                Assert.Empty(await store.GetAllAsync());
            }
            await store.DeleteAllAsync(false);
            Assert.Empty(await store.GetAllAsync());
            Assert.DoesNotContain(first, ReadShared(path));
            Assert.DoesNotContain(second, ReadShared(path));
            Assert.Equal(0L, new FileInfo(path + "-wal").Length);
            await store.AddAsync("new record");
            Assert.Single(await store.GetAllAsync());
        }
        finally { File.Delete(path); }
    }
}
