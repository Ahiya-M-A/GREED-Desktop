using System.Globalization;
using System.IO;
using GREED.Desktop.Models;
using Microsoft.Data.Sqlite;

namespace GREED.Desktop.Services;

public sealed class DeviceRepository(AppPaths paths)
{
    private string ConnectionString => new SqliteConnectionStringBuilder { DataSource = Path.Combine(paths.DataDirectory, "greed.db") }.ToString();

    public async Task InitializeAsync()
    {
        try
        {
            await using var db = new SqliteConnection(ConnectionString);
            await db.OpenAsync();
            var cmd = db.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS Devices (
                  Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Model TEXT NOT NULL,
                  DeviceType TEXT NOT NULL, Connection TEXT NOT NULL,
                  LastSeenUtc TEXT NOT NULL, Trusted INTEGER NOT NULL DEFAULT 0,
                  IpAddress TEXT, LastConnectedUtc TEXT, AutoConnect INTEGER NOT NULL DEFAULT 0,
                  PublicKey TEXT, TrustedExpiresUtc TEXT);
                CREATE TABLE IF NOT EXISTS ConnectionHistory (
                  Id INTEGER PRIMARY KEY AUTOINCREMENT, DeviceId TEXT NOT NULL,
                  ConnectedUtc TEXT NOT NULL, DisconnectedUtc TEXT, Connection TEXT NOT NULL,
                  Error TEXT);
                """;
            await cmd.ExecuteNonQueryAsync();
            await EnsureColumnAsync(db, "Devices", "IpAddress", "TEXT");
            await EnsureColumnAsync(db, "Devices", "LastConnectedUtc", "TEXT");
            await EnsureColumnAsync(db, "Devices", "AutoConnect", "INTEGER NOT NULL DEFAULT 0");
            await EnsureColumnAsync(db, "Devices", "PublicKey", "TEXT");
            await EnsureColumnAsync(db, "Devices", "TrustedExpiresUtc", "TEXT");
            await EnsureColumnAsync(db, "ConnectionHistory", "Error", "TEXT");
        }
        catch (Exception ex) { Serilog.Log.Error(ex, "SQLite initialization failed"); throw; }
    }

    public async Task<IReadOnlyList<DeviceInfo>> GetDevicesAsync(bool trustedOnly = false)
    {
        var results = new List<DeviceInfo>();
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync();
        var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Model, DeviceType, Connection, IpAddress, Trusted, AutoConnect,
                   LastConnectedUtc, PublicKey, TrustedExpiresUtc
            FROM Devices WHERE ($trustedOnly = 0 OR Trusted = 1) ORDER BY Name COLLATE NOCASE
            """;
        cmd.Parameters.AddWithValue("$trustedOnly", trustedOnly ? 1 : 0);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var expiry = ParseDate(reader.IsDBNull(10) ? null : reader.GetString(10));
            var trusted = reader.GetInt32(6) == 1 && (expiry is null || expiry > DateTimeOffset.UtcNow);
            results.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                Enum.TryParse<ConnectionKind>(reader.GetString(4), out var kind) ? kind : ConnectionKind.Wifi,
                trusted ? "Trusted" : "Pairing required", reader.IsDBNull(5) ? null : reader.GetString(5),
                expiry is null ? null : $"Authorization expires {expiry:yyyy-MM-dd}", null, trusted,
                reader.GetInt32(7) == 1, ParseDate(reader.IsDBNull(8) ? null : reader.GetString(8)),
                reader.IsDBNull(9) ? null : reader.GetString(9)));
        }
        return results;
    }

    public async Task SaveTrustedDeviceAsync(DeviceInfo device, string publicKey, TimeSpan trustPeriod, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(ConnectionString);
        await db.OpenAsync(ct);
        var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Devices (Id, Name, Model, DeviceType, Connection, LastSeenUtc, Trusted, IpAddress, PublicKey, TrustedExpiresUtc)
            VALUES ($id, $name, $model, $type, $connection, $now, 1, $ip, $key, $expires)
            ON CONFLICT(Id) DO UPDATE SET Name=CASE WHEN Devices.Trusted=1 THEN Devices.Name ELSE excluded.Name END, Model=excluded.Model,
              DeviceType=excluded.DeviceType, Connection=excluded.Connection, LastSeenUtc=excluded.LastSeenUtc,
              Trusted=1, IpAddress=excluded.IpAddress, PublicKey=excluded.PublicKey,
              TrustedExpiresUtc=excluded.TrustedExpiresUtc
            """;
        cmd.Parameters.AddWithValue("$id", device.Id);
        cmd.Parameters.AddWithValue("$name", device.Name);
        cmd.Parameters.AddWithValue("$model", device.Model);
        cmd.Parameters.AddWithValue("$type", device.DeviceType);
        cmd.Parameters.AddWithValue("$connection", device.Connection.ToString());
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$ip", (object?)device.Address ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$key", publicKey);
        cmd.Parameters.AddWithValue("$expires", DateTimeOffset.UtcNow.Add(trustPeriod).ToString("O", CultureInfo.InvariantCulture));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task RenameDeviceAsync(string id, string name, CancellationToken ct = default) => ExecuteDeviceAsync(
        "UPDATE Devices SET Name=$value WHERE Id=$id", id, name, ct);

    public Task SetAutoConnectAsync(string id, bool enabled, CancellationToken ct = default) => ExecuteDeviceAsync(
        "UPDATE Devices SET AutoConnect=$value WHERE Id=$id", id, enabled ? 1 : 0, ct);

    public async Task RevokeTrustAsync(string id, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        var cmd = db.CreateCommand(); cmd.CommandText = "UPDATE Devices SET Trusted=0, PublicKey=NULL, TrustedExpiresUtc=NULL, AutoConnect=0 WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id); await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task RemoveDeviceAsync(string id, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var hist = db.CreateCommand(); hist.Transaction = (SqliteTransaction)tx; hist.CommandText = "DELETE FROM ConnectionHistory WHERE DeviceId=$id";
        hist.Parameters.AddWithValue("$id", id); await hist.ExecuteNonQueryAsync(ct);
        var cmd = db.CreateCommand(); cmd.Transaction = (SqliteTransaction)tx; cmd.CommandText = "DELETE FROM Devices WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id); await cmd.ExecuteNonQueryAsync(ct); await tx.CommitAsync(ct);
    }

    public async Task<long> RecordConnectionStartAsync(string id, ConnectionKind connection, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        await using var tx = await db.BeginTransactionAsync(ct);
        var cmd = db.CreateCommand(); cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = "INSERT INTO ConnectionHistory (DeviceId, ConnectedUtc, Connection) VALUES ($id,$now,$connection); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$connection", connection.ToString()); var value = (long)(await cmd.ExecuteScalarAsync(ct) ?? 0L);
        var update = db.CreateCommand(); update.Transaction = (SqliteTransaction)tx;
        update.CommandText = "UPDATE Devices SET Connection=$connection, LastConnectedUtc=$now, LastSeenUtc=$now WHERE Id=$id";
        update.Parameters.AddWithValue("$id", id); update.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        update.Parameters.AddWithValue("$connection", connection.ToString()); await update.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct); return value;
    }

    public async Task RecordConnectionEndAsync(long historyId, string? error = null, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        var cmd = db.CreateCommand(); cmd.CommandText = "UPDATE ConnectionHistory SET DisconnectedUtc=$now, Error=$error WHERE Id=$id";
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value); cmd.Parameters.AddWithValue("$id", historyId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ConnectionHistoryEntry>> GetConnectionHistoryAsync(int limit = 100, CancellationToken ct = default)
    {
        var rows = new List<ConnectionHistoryEntry>();
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        var cmd = db.CreateCommand(); cmd.CommandText = """
            SELECT h.Id, h.DeviceId, COALESCE(d.Name, h.DeviceId), h.ConnectedUtc, h.DisconnectedUtc, h.Connection, h.Error
            FROM ConnectionHistory h LEFT JOIN Devices d ON d.Id=h.DeviceId
            ORDER BY h.Id DESC LIMIT $limit
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            ParseDate(reader.GetString(3)) ?? DateTimeOffset.MinValue,
            ParseDate(reader.IsDBNull(4) ? null : reader.GetString(4)), reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6)));
        return rows;
    }

    private async Task ExecuteDeviceAsync(string sql, string id, object value, CancellationToken ct)
    {
        await using var db = new SqliteConnection(ConnectionString); await db.OpenAsync(ct);
        var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$value", value); await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task EnsureColumnAsync(SqliteConnection db, string table, string column, string declaration)
    {
        var check = db.CreateCommand(); check.CommandText = $"PRAGMA table_info({table})";
        await using var reader = await check.ExecuteReaderAsync();
        while (await reader.ReadAsync()) if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return;
        await reader.DisposeAsync();
        var alter = db.CreateCommand(); alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {declaration}";
        await alter.ExecuteNonQueryAsync();
    }

    private static DateTimeOffset? ParseDate(string? value) => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
        DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
}

public sealed record ConnectionHistoryEntry(long Id, string DeviceId, string DeviceName, DateTimeOffset ConnectedUtc,
    DateTimeOffset? DisconnectedUtc, string Connection, string? Error);
