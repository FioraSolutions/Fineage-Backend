using System.Text;
using Fineage.Accounts;
using Fineage.Net.Host;
using Npgsql;

namespace Fineage.Login;

public static partial class Cli
{
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null,
        IAccountStore? store = null)
    {
        output ??= Console.Out;
        error ??= Console.Error;
        var rest = new List<string>(args);
        string? explicitDatabaseUrl = TakeOption(rest, "--database");
        string? databaseUrl = explicitDatabaseUrl
            ?? Environment.GetEnvironmentVariable(AccountStoreFactory.DatabaseUrlEnv);
        string? httpPortText = TakeOption(rest, "--http-port")
            ?? Environment.GetEnvironmentVariable("FINEAGE_LOGIN_HTTP_PORT")
            ?? "5080";
        if (!int.TryParse(httpPortText, out int httpPort) || httpPort is < 1 or > 65535)
        {
            error.WriteLine("invalid --http-port");
            return 1;
        }

        string bindText = TakeOption(rest, "--bind")
            ?? Environment.GetEnvironmentVariable("FINEAGE_BIND")
            ?? BindAddress.Default;
        if (!BindAddress.TryResolve(bindText, out var bindAddress, out string bindDisplay))
        {
            error.WriteLine("invalid --bind");
            return 1;
        }

        if (rest.Count == 0)
            return await ListenAsync(store, databaseUrl, bindAddress, bindDisplay, httpPort, output, error).ConfigureAwait(false) ? 0 : 1;

        string cmd = rest[0].ToLowerInvariant();
        if (cmd == "migrate")
            return RunMigrations(rest[1..], explicitDatabaseUrl, databaseUrl, output, error);
        if (cmd is not ("register" or "login" or "create" or "select" or "play" or "backfill-normalized"))
            return Usage(error);

        if (cmd is "backfill-normalized")
        {
            bool force = rest.Contains("--force", StringComparer.Ordinal);
            if (rest.Count is not (1 or 2) || (rest.Count == 2 && !force))
                return Usage(error);
            try
            {
                using var opened = store == null ? AccountStoreFactory.Open(databaseUrl) : null;
                (opened ?? (PostgresAccountStore)store!).BackfillNormalizedFromSnapshot(forceReimport: force);
                output.WriteLine("backfilled normalized character/item/quest tables from store_snapshot");
                return 0;
            }
            catch (Exception ex)
            {
                error.WriteLine("backfill-normalized failed: " + ex.Message);
                return 1;
            }
        }

        IAccountStore accounts;
        try
        {
            accounts = store ?? AccountStoreFactory.Open(databaseUrl);
        }
        catch (Exception ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }

        // CLI one-shots stay developer-friendly; listen path enforces secret separately.
        var handoff = ZoneTicketStore.ForEnvironment(accounts);
        var service = new LoginService(
            accounts,
            handoff,
            WorldStatePunishments.Gate(accounts),
            LoginServiceDependencies.Create(TimeProvider.System),
            deleteAfterDays: CharacterRules.DeleteAfterDays,
            create: CharacterCreateOptions.FromEnvironment());
        switch (cmd)
        {
            case "register":
                return rest.Count == 3
                    ? PrintSession(output, error, service.Register(rest[1], rest[2]), "registered")
                    : Usage(error);
            case "login":
                return rest.Count == 3
                    ? PrintSession(output, error, service.Login(rest[1], rest[2], LoginCliPeer.Loopback), "login ok")
                    : Usage(error);
            case "create":
                return rest.Count == 5
                    ? Create(output, error, service, rest[1], rest[2], rest[3], rest[4])
                    : Usage(error);
            case "select":
                return rest.Count == 4
                    ? Select(output, error, service, rest[1], rest[2], rest[3])
                    : Usage(error);
            case "play":
                return rest.Count == 5
                    ? Play(output, error, service, rest[1], rest[2], rest[3], rest[4])
                    : Usage(error);
            default:
                return Usage(error);
        }
    }

    static int RunMigrations(
        List<string> args,
        string? explicitDatabaseUrl,
        string? databaseUrl,
        TextWriter output,
        TextWriter error)
    {
        bool planOnly = false;
        bool adoptChecksums = false;
        foreach (string arg in args)
        {
            switch (arg)
            {
                case "--plan":
                case "--dry-run":
                    planOnly = true;
                    break;
                case "--adopt-checksums":
                    adoptChecksums = true;
                    break;
                default:
                    return Usage(error);
            }
        }

        if (planOnly && adoptChecksums)
            return Usage(error);

        try
        {
            MigrationRunner runner = MigrationRunner.CreateDefault();
            string migrateUrl = PostgresConnectionStrings.ResolveMigrate(
                explicitUrl: explicitDatabaseUrl,
                runtimeConnectionString: databaseUrl);
            PostgresConnectionStrings.EnsureProcessRole(migrateUrl, PostgresConnectionStrings.ProcessRole.Migrate);
            using var conn = PostgresConnectionStrings.OpenMigrationConnection(migrateUrl);
            var database = new NpgsqlMigrationDatabase(conn);

            if (planOnly)
            {
                ReportPlan(runner, runner.Plan(database), output, error);
                return 0;
            }

            if (adoptChecksums)
            {
                int adopted = runner.AdoptChecksums(database);
                output.WriteLine(adopted == 0
                    ? "migrations: every applied migration already has a checksum"
                    : $"migrations: adopted checksums for {adopted} legacy migration(s)");
                return 0;
            }

            MigrationPlan applied = runner.Apply(database);
            foreach (string warning in runner.Warnings(applied))
                error.WriteLine("warning: " + warning);
            output.WriteLine(applied.Pending.Count == 0
                ? $"migrations: up to date ({applied.Applied.Count} applied)"
                : $"migrations: applied {applied.Pending.Count} pending migration(s)");
            return 0;
        }
        catch (MigrationException ex)
        {
            error.WriteLine("migration check failed: " + ex.Message);
            WriteExceptionChain(error, ex);
            return 1;
        }
        catch (Exception ex)
        {
            error.WriteLine("migrate failed:");
            WriteExceptionChain(error, ex);
            return 1;
        }
    }

    static void WriteExceptionChain(TextWriter error, Exception ex)
    {
        var chain = new StringBuilder();
        for (Exception? cur = ex; cur != null; cur = cur.InnerException)
            chain.Append("  ").Append(cur.GetType().FullName).Append(": ").AppendLine(cur.Message);
        error.Write(chain);
    }

    static void ReportPlan(MigrationRunner runner, MigrationPlan plan, TextWriter output, TextWriter error)
    {
        foreach (string warning in runner.Warnings(plan))
            error.WriteLine("warning: " + warning);
        output.WriteLine(
            $"migrations: applied={plan.Applied.Count} pending={plan.Pending.Count} unverified={plan.AppliedWithoutChecksum.Count}");
        foreach (MigrationScript script in plan.Pending)
            output.WriteLine("  pending " + script.Id);
        if (plan.Pending.Count == 0)
            output.WriteLine("migrations: up to date");
    }

    static int Create(TextWriter output, TextWriter error, LoginService service, string account, string password, string name, string archetype)
    {
        var session = service.AccountExists(account)
            ? service.Login(account, password, LoginCliPeer.Loopback)
            : service.Register(account, password);
        if (!session.Ok || session.Value == null)
            return Fail(error, session.Code, session.Message);
        if (!HumanClasses.TryParseArchetype(archetype, out int classId))
            return Fail(error, "class_not_supported", "Choose fighter or mystic.");
        var created = service.CreateHuman(session.Value, name, classId);
        if (!created.Ok || created.Value == null)
            return Fail(error, created.Code, created.Message);
        output.WriteLine($"created account={created.Value.Account} character={created.Value.Name} id={created.Value.Id} classId={created.Value.ClassId}");
        return 0;
    }

    static int Select(TextWriter output, TextWriter error, LoginService service, string account, string password, string name)
    {
        var session = service.Login(account, password, LoginCliPeer.Loopback);
        if (!session.Ok || session.Value == null)
            return Fail(error, session.Code, session.Message);
        var ticket = service.Select(session.Value, 0, name);
        if (!ticket.Ok || ticket.Value == null)
            return Fail(error, ticket.Code, ticket.Message);
        PrintHandoff(output, ticket.Value);
        return 0;
    }

    static int Play(TextWriter output, TextWriter error, LoginService service, string account, string password, string name, string archetype)
    {
        if (!HumanClasses.TryParseArchetype(archetype, out int classId))
            return Fail(error, "class_not_supported", "Choose fighter or mystic.");
        var ticket = service.Play(account, password, name, classId);
        if (!ticket.Ok || ticket.Value == null)
            return Fail(error, ticket.Code, ticket.Message);
        PrintHandoff(output, ticket.Value);
        return 0;
    }

    static int PrintSession(TextWriter output, TextWriter error, LoginResult<string> result, string label)
    {
        if (!result.Ok || result.Value == null)
            return Fail(error, result.Code, result.Message);
        output.WriteLine($"{label} account={result.Value}");
        return 0;
    }

    static void PrintHandoff(TextWriter output, HandoffTicket ticket) =>
        LoginAcceptance.WriteHandoff(output, ticket.Account, ticket.CharacterName, ticket.ClassId, ticket.Token,
            ticket.ZoneHost, ticket.ZonePort, ticket.ExpiresUnixSeconds);

    static int Fail(TextWriter error, string code, string message)
    {
        error.WriteLine($"error {code}: {message}");
        return 1;
    }

    static int Usage(TextWriter error)
    {
        error.WriteLine("""
            usage:
              Fineage.Login --selftest
              Fineage.Login register <account> <password>
              Fineage.Login login <account> <password>
              Fineage.Login create <account> <password> <name> <fighter|mystic>
              Fineage.Login select <account> <password> <name>
              Fineage.Login play <account> <password> <name> <fighter|mystic>
              Fineage.Login [--bind 0.0.0.0] [--http-port 5080] [--database <conn>]
              Fineage.Login backfill-normalized [--force] # re-project from store_snapshot (refuses when snapshot_imported is set unless --force)
              Fineage.Login migrate --plan                # non-mutating pending/checksum plan (deploy preflight)
              Fineage.Login migrate                       # apply pending migrations
              Fineage.Login migrate --adopt-checksums     # explicitly stamp checksums on pre-checksum rows
              # PostgreSQL only. FINEAGE_DATABASE_URL=Host=...;Database=fineage;...
              # Net TCP login port: FINEAGE_NET_LOGIN_PORT (default 9106)
            """);
        return 1;
    }

    static string? TakeOption(List<string> args, string name)
    {
        int i = args.IndexOf(name);
        if (i < 0 || i + 1 >= args.Count)
            return null;
        string value = args[i + 1];
        args.RemoveAt(i + 1);
        args.RemoveAt(i);
        return value;
    }
}
