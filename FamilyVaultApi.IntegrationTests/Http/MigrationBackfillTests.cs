using System.Data.Common;
using FamilyVaultApi.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FamilyVaultApi.IntegrationTests.Http
{
    // Roda só quando FV_SQLSERVER_MIGRATION_TEST (connection string de um SQL Server local) existe; senão fica ignorado com o motivo
    public sealed class SqlServerMigrationFactAttribute : FactAttribute
    {
        public const string Variable = "FV_SQLSERVER_MIGRATION_TEST";

        public SqlServerMigrationFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
                Skip = $"Defina {Variable} com a connection string de um SQL Server local (ex.: Server=.\\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=True) para testar a migration no SQL Server.";
        }
    }

    // A migration AddUserCurrency preenche BRL nas linhas que já existiam (tb_user, transactions, charges)
    public class MigrationBackfillTests
    {
        private const string BeforeAddUserCurrency = "20261201224206_AddChargeSuggestedNewCategoryName";
        private static readonly string[] Tables = { "tb_user", "transactions", "charges" };

        // ---------- SQLite: o default do modelo ----------

        [Fact]
        public async Task Sqlite_RowInsertedWithoutCurrency_ShouldGetBrlInUsersTransactionsAndCharges()
        {
            await using var connection = new SqliteConnection("DataSource=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<DatabaseContext>().UseSqlite(connection).Options;
            await using (var context = new DatabaseContext(options))
                await context.Database.EnsureCreatedAsync();

            // Chaves estrangeiras desligadas: só a coluna currency importa aqui
            await ExecuteAsync(connection, "PRAGMA foreign_keys=OFF");
            foreach (var table in Tables)
            {
                await InsertWithoutCurrencyAsync(connection, table);

                var currencies = await QueryAsync(connection, $"SELECT currency FROM \"{table}\"");
                currencies.Should().ContainSingle().Which.Should().Be("BRL", because: $"{table} deve preencher a moeda padrão");
            }
        }

        private static async Task InsertWithoutCurrencyAsync(SqliteConnection connection, string table)
        {
            var columns = new List<string>();
            var values = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = $"PRAGMA table_info(\"{table}\")";
                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var name = reader.GetString(1);
                    var type = reader.GetString(2).ToUpperInvariant();
                    var notNull = reader.GetInt32(3) == 1;
                    var hasDefault = !reader.IsDBNull(4);
                    var isPk = reader.GetInt32(5) > 0;

                    if (name == "currency" || hasDefault || !notNull && !isPk)
                        continue;
                    if (isPk && type == "INTEGER")
                        continue; // rowid automático

                    columns.Add($"\"{name}\"");
                    values.Add(isPk || type is "TEXT" or "" || type.StartsWith("VARCHAR") || type.StartsWith("CHAR") || type.StartsWith("NVARCHAR")
                        ? $"'{Guid.NewGuid():N}'"
                        : type.Contains("BLOB") ? "x'00'" : "0");
                }
            }

            await ExecuteAsync(connection, $"INSERT INTO \"{table}\" ({string.Join(", ", columns)}) VALUES ({string.Join(", ", values)})");
        }

        // ---------- SQL Server: migra até a anterior, insere por SQL e migra até a última ----------

        [SqlServerMigrationFact]
        public async Task SqlServer_MigratingFromThePreviousMigration_ShouldBackfillBrlInExistingRows()
        {
            var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(SqlServerMigrationFactAttribute.Variable))
            {
                InitialCatalog = $"fv_migtest_{Guid.NewGuid():N}",
                TrustServerCertificate = true
            };
            var options = new DbContextOptionsBuilder<DatabaseContext>().UseSqlServer(builder.ConnectionString).Options;
            await using var context = new DatabaseContext(options);

            try
            {
                var migrator = context.GetService<IMigrator>();
                await migrator.MigrateAsync(BeforeAddUserCurrency);

                var connection = context.Database.GetDbConnection();
                await connection.OpenAsync();
                foreach (var table in Tables)
                    await ExecuteAsync(connection, $"ALTER TABLE [{table}] NOCHECK CONSTRAINT ALL"); // só a coluna currency importa
                foreach (var table in Tables)
                    await InsertWithoutCurrencyAsync(connection, table);

                await migrator.MigrateAsync();

                foreach (var table in Tables)
                {
                    var currencies = await QueryAsync(connection, $"SELECT currency FROM [{table}]");
                    currencies.Should().ContainSingle().Which.Should().Be("BRL", because: $"{table} existia antes da migration");
                }

                (await QueryAsync(connection, "SELECT COUNT(*) FROM exchange_rates")).Should().ContainSingle().Which.Should().Be("0");
            }
            finally
            {
                await context.Database.CloseConnectionAsync();
                SqlConnection.ClearAllPools();
                await context.Database.EnsureDeletedAsync();
            }
        }

        // Insere uma linha só com as colunas obrigatórias sem default, por tipo (as chaves estrangeiras estão desligadas)
        private static async Task InsertWithoutCurrencyAsync(DbConnection connection, string table)
        {
            var columns = new List<string>();
            var values = new List<string>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"
                    SELECT c.COLUMN_NAME, c.DATA_TYPE, c.CHARACTER_MAXIMUM_LENGTH
                    FROM INFORMATION_SCHEMA.COLUMNS c
                    WHERE c.TABLE_NAME = @t
                      AND c.IS_NULLABLE = 'NO'
                      AND c.COLUMN_DEFAULT IS NULL
                      AND c.COLUMN_NAME <> 'currency'
                      AND COLUMNPROPERTY(OBJECT_ID(c.TABLE_SCHEMA + '.' + c.TABLE_NAME), c.COLUMN_NAME, 'IsIdentity') = 0
                      AND COLUMNPROPERTY(OBJECT_ID(c.TABLE_SCHEMA + '.' + c.TABLE_NAME), c.COLUMN_NAME, 'IsComputed') = 0";
                var parameter = command.CreateParameter();
                parameter.ParameterName = "@t";
                parameter.Value = table;
                command.Parameters.Add(parameter);

                using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var length = reader.IsDBNull(2) ? 36 : reader.GetInt32(2);
                    columns.Add($"[{reader.GetString(0)}]");
                    values.Add(reader.GetString(1).ToLowerInvariant() switch
                    {
                        "nvarchar" or "varchar" or "char" or "nchar" => $"LEFT(CONVERT(varchar(36), NEWID()), {(length <= 0 ? 36 : Math.Min(length, 36))})",
                        "datetime2" or "datetime" or "smalldatetime" or "date" or "datetimeoffset" => "SYSUTCDATETIME()",
                        "uniqueidentifier" => "NEWID()",
                        "varbinary" or "binary" => "0x00",
                        _ => "0" // int, bit, decimal, float...
                    });
                }
            }

            await ExecuteAsync(connection, $"INSERT INTO [{table}] ({string.Join(", ", columns)}) VALUES ({string.Join(", ", values)})");
        }

        private static async Task ExecuteAsync(DbConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }

        private static async Task<List<string>> QueryAsync(DbConnection connection, string sql)
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            using var reader = await command.ExecuteReaderAsync();
            var result = new List<string>();
            while (await reader.ReadAsync())
                result.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
            return result;
        }
    }
}
