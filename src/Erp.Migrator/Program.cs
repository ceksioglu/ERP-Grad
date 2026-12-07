using DbUp.Engine;
using DbUp.Engine.Output;
using Erp.Migrator;

// Builds or updates the database.
//   dotnet run --project src/Erp.Migrator -- [--connection "<connection string>"] [--seed]
// Without --connection it uses ERP_DB_CONNECTION, or else the docker compose database.
// --seed also loads the sample data (once); use it for development and tests only.

const string ComposeDatabase = "Host=localhost;Port=5433;Database=erp;Username=erp;Password=erp_local";
const string Usage = "Usage: Erp.Migrator [--connection \"<connection string>\"] [--seed]";

string? connection = null;
var seed = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seed":
            seed = true;
            break;
        case "--connection":
            if (i + 1 == args.Length)
            {
                Console.Error.WriteLine("--connection needs a connection string.");
                return 2;
            }
            connection = args[++i];
            break;
        case "--help" or "-h":
            Console.WriteLine(Usage);
            return 0;
        default:
            Console.Error.WriteLine($"Unknown argument: {args[i]}");
            Console.Error.WriteLine(Usage);
            return 2;
    }
}

connection ??= Environment.GetEnvironmentVariable("ERP_DB_CONNECTION") ?? ComposeDatabase;

DatabaseUpgradeResult result;
try
{
    result = MigrationRunner.Run(connection, seed, new ConsoleUpgradeLog());
}
catch (Exception error) // the server can't be reached, the login is wrong, ...
{
    Console.Error.WriteLine($"Could not reach the database: {error.Message}");
    return 1;
}

if (!result.Successful)
{
    Console.Error.WriteLine($"Failed on {result.ErrorScript?.Name}: {result.Error?.Message}");
    return 1;
}

Console.WriteLine(result.Scripts.Any()
    ? $"Ran {result.Scripts.Count()} script(s). The database is up to date."
    : "Nothing to run. The database is up to date.");
return 0;
