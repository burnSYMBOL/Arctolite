using Microsoft.Data.Sqlite;

namespace Arctolite.Core.Apps.Maps.Offline;

/// <summary>
/// One downloaded area's tiles in an MBTiles 1.3 file (SQLite: the standard format QGIS, MapLibre Native and others
/// read). Rows use the TMS y (flipped) as the spec says; callers use XYZ. Tiles are stored uncompressed; a tile that
/// the server had nothing for (empty sea) is kept as an empty blob so it isn't fetched again. Not thread-safe:
/// one writer, or one reader per thread.
/// </summary>
public sealed class MbTiles : IDisposable
{
    readonly SqliteConnection _db;
    SqliteTransaction? _tx;
    SqliteCommand? _put, _get;

    MbTiles(SqliteConnection db) => _db = db;

    public static MbTiles Open(string path, bool write)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = write ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            Pooling = false, // the file must be deletable as soon as it's closed
        }.ToString();
        var db = new SqliteConnection(cs);
        db.Open();
        var m = new MbTiles(db);
        if (write)
        {
            m.Exec("CREATE TABLE IF NOT EXISTS metadata (name TEXT PRIMARY KEY, value TEXT)");
            m.Exec("CREATE TABLE IF NOT EXISTS tiles (zoom_level INTEGER, tile_column INTEGER, tile_row INTEGER, tile_data BLOB)");
            m.Exec("CREATE UNIQUE INDEX IF NOT EXISTS tile_index ON tiles (zoom_level, tile_column, tile_row)");
        }
        return m;
    }

    void Exec(string sql)
    {
        using var c = _db.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    public void SetMeta(string name, string value)
    {
        using var c = _db.CreateCommand();
        c.CommandText = "INSERT OR REPLACE INTO metadata (name, value) VALUES ($n, $v)";
        c.Parameters.AddWithValue("$n", name);
        c.Parameters.AddWithValue("$v", value);
        c.Transaction = _tx;
        c.ExecuteNonQuery();
    }

    public string? GetMeta(string name)
    {
        using var c = _db.CreateCommand();
        c.CommandText = "SELECT value FROM metadata WHERE name = $n";
        c.Parameters.AddWithValue("$n", name);
        return c.ExecuteScalar() as string;
    }

    /// <summary>Writes go in batches: call <see cref="Commit"/> now and then and at the end.</summary>
    public void Put(int z, int x, int y, byte[] data)
    {
        _tx ??= _db.BeginTransaction();
        if (_put is null)
        {
            _put = _db.CreateCommand();
            _put.CommandText = "INSERT OR REPLACE INTO tiles (zoom_level, tile_column, tile_row, tile_data) VALUES ($z, $x, $y, $d)";
            _put.Parameters.Add("$z", SqliteType.Integer);
            _put.Parameters.Add("$x", SqliteType.Integer);
            _put.Parameters.Add("$y", SqliteType.Integer);
            _put.Parameters.Add("$d", SqliteType.Blob);
        }
        _put.Transaction = _tx;
        _put.Parameters["$z"].Value = z;
        _put.Parameters["$x"].Value = x;
        _put.Parameters["$y"].Value = FlipY(z, y);
        _put.Parameters["$d"].Value = data;
        _put.ExecuteNonQuery();
    }

    public void Commit()
    {
        _tx?.Commit();
        _tx?.Dispose();
        _tx = null;
    }

    /// <summary>The tile (XYZ), an empty array for "nothing here", or null when this file doesn't have it.</summary>
    public byte[]? Get(int z, int x, int y)
    {
        if (_get is null)
        {
            _get = _db.CreateCommand();
            _get.CommandText = "SELECT tile_data FROM tiles WHERE zoom_level = $z AND tile_column = $x AND tile_row = $y";
            _get.Parameters.Add("$z", SqliteType.Integer);
            _get.Parameters.Add("$x", SqliteType.Integer);
            _get.Parameters.Add("$y", SqliteType.Integer);
        }
        _get.Parameters["$z"].Value = z;
        _get.Parameters["$x"].Value = x;
        _get.Parameters["$y"].Value = FlipY(z, y);
        return _get.ExecuteScalar() switch { byte[] b => b, DBNull or null => null, _ => null };
    }

    public bool Has(int z, int x, int y) => Get(z, x, y) is not null;

    public long Count()
    {
        using var c = _db.CreateCommand();
        c.CommandText = "SELECT COUNT(*) FROM tiles";
        return (long)(c.ExecuteScalar() ?? 0L);
    }

    static int FlipY(int z, int y) => (1 << z) - 1 - y;

    public void Dispose()
    {
        try { Commit(); } catch { }
        _put?.Dispose();
        _get?.Dispose();
        _db.Dispose();
    }
}
