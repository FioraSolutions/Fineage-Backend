using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    void HydrateClanWorldFromNormalized()
    {
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            var graph = NormalizedStoreReader.LoadClanWorld(conn);
            if (graph.Clans.Count == 0
                && graph.Crests.Count == 0
                && graph.ClanHalls.Count == 0
                && graph.Castles.Count == 0
                && graph.SiegableClanHalls.Count == 0
                && graph.ManorProduction.Count == 0)
            {
                return;
            }

            bool previous = _inner.EmitSnapshots;
            _inner.EmitSnapshots = false;
            try
            {
                _inner.ImportClanWorldGraph(graph);
            }
            finally
            {
                _inner.EmitSnapshots = previous;
            }
        }
    }
}