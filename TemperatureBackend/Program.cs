using Microsoft.Data.Sqlite;
using Dapper;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();

builder.Services.AddScoped(_ =>
{
    var connection = new SqliteConnection("Data Source=temperature.db");
    connection.Open();
    return connection;
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<SqliteConnection>();
    db.Execute(@"
        CREATE TABLE IF NOT EXISTS temperature_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            value REAL NOT NULL,
            measured_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS current_temperature (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            value REAL NOT NULL,
            measured_at TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS hourly_stats (
            hour TEXT PRIMARY KEY,
            avg_temp REAL,
            min_temp REAL,
            max_temp REAL,
            count INTEGER
        );
        CREATE TABLE IF NOT EXISTS previous_temperature (
        id INTEGER PRIMARY KEY CHECK(id = 1),
        value REAL NOT NULL,
        measured_at TEXT NOT NULL
        );
        

        INSERT OR IGNORE INTO current_temperature (id, value, measured_at) 
        VALUES (1, 0.0, '2000-01-01T00:00:00Z');
    ");
}

app.MapPost("/temperature", async (Measurement m, SqliteConnection db) => {

    var oldValue = await db.QueryFirstOrDefaultAsync<Measurement>(
        "SELECT value, measured_at as MeasuredAt FROM current_temperature WHERE id = 1");

    if (oldValue != null)
    {
        await db.ExecuteAsync(@"
            UPDATE previous_temperature 
            SET value = @Value, measured_at = @MeasuredAt 
            WHERE id = 1", oldValue);
    }

    await db.ExecuteAsync(
        "INSERT INTO temperature_events (value, measured_at) VALUES (@Value, @MeasuredAt)", m);

    await db.ExecuteAsync(
        "UPDATE current_temperature SET value = @Value, measured_at = @MeasuredAt WHERE id = 1", m);

    if (oldValue != null)
    {
        if (oldValue.Value - m.Value >= 5)
        {
            Console.WriteLine("ALARM: Temperaturen falt drastisk!");
        }
    }

    return Results.Ok(new
    {
        message = "Måling behandlet",
        nyVerdi = m.Value,
        forrigeVerdi = oldValue?.Value
    });
});

app.MapPost("/batch/rebuild", async (SqliteConnection db) =>
{
    await db.ExecuteAsync("DELETE FROM hourly_stats");

    var sql = @"
        INSERT INTO hourly_stats (hour, avg_temp, min_temp, max_temp, count)
        SELECT
            strftime('%Y-%m-%d %H:00', measured_at) AS hour,
            AVG(value),
            MIN(value),
            MAX(value),
            COUNT(*)
        FROM temperature_events
        GROUP BY hour";

    int rader = await db.ExecuteAsync(sql);
    return Results.Ok(new { message = "Statistikk gjenoppbygget", raderBehandlet = rader });
});

app.MapGet("/temperature/current", async (SqliteConnection db) =>
    await db.QuerySingleAsync("SELECT * FROM current_temperature WHERE id = 1"));

app.MapGet("/temperature/history", async (SqliteConnection db) =>
    await db.QueryAsync("SELECT * FROM temperature_events ORDER BY measured_at DESC LIMIT 50"));


if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

app.Run();

public record Measurement(double Value, string MeasuredAt);