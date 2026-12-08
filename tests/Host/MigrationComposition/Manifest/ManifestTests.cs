using ALKAROS.Host.Composition.Migrations;
using ALKAROS.Host.Tests.Fixtures;
using Xunit;

namespace ALKAROS.Host.Tests.Manifest;

public sealed class ManifestTests : IDisposable
{
    private static readonly string[] FirstEntryTables = ["idempotency_keys"];
    private static readonly string[] RuntimeManifestIds =
    [
        "001", "002", "003", "005", "006", "007", "008", "009", "010", "011", "012", "013", "014", "015", "016", "017", "018", "019", "020", "021", "022", "023", "024", "025", "026", "027", "028", "029", "030", "031", "032", "033", "034", "035", "036", "037", "038", "039", "040", "041", "042", "043", "044", "045", "046", "047", "048", "049", "050", "051", "052", "053", "054", "055", "056", "057", "058", "059", "060", "061", "062", "063", "064", "065", "066", "067", "068", "069", "070", "071", "072", "073", "074", "075", "076", "077", "078", "079", "080", "081", "082", "083", "084", "085", "086", "087", "088", "089", "090", "091", "092", "093", "094", "095", "096", "097", "098", "099", "100", "101", "102", "103", "104", "105", "106", "107", "108", "109", "110", "111", "112", "113", "114", "115", "116", "117", "118", "119", "120", "121", "122", "123", "124", "125", "126", "127", "128", "129", "130", "131", "132", "133", "134", "135", "136", "137", "138", "139", "140", "141", "142", "143", "144", "145", "146", "147", "148", "149", "150", "151", "152", "153", "154", "155", "156", "157", "158", "159", "160", "161", "162", "163", "164", "165", "166", "167", "168", "169", "170", "171", "172", "173", "174", "175", "176", "177", "178", "179", "180", "181", "182", "183", "184", "185", "186", "187", "188", "189", "190", "191", "192", "193", "194", "195", "196", "197", "198", "199", "200", "201", "202", "203", "204", "205", "206", "207", "208", "209", "210", "211", "212", "213", "214", "215", "216", "217", "218", "219", "220", "221", "222", "223", "224", "225", "226", "227", "228", "229", "230", "231", "232", "233", "234", "235", "236", "237", "238"
    ];
    // V1-RMD-244: this literal (and RuntimeManifestIds/the count below) has
    // now gone stale THREE times (098 in V1-RMD-157, 099 in V1-WTR-012, and
    // everything from 126 onward here) — each real new migration position
    // must update this test in the same diff, same discipline as
    // MigrationManifest.PhaseBMax's own doc-comment already demands.
    // V1-RMD-258: updated again for migration 141 (card_settlement_attempts
    // bill_id backfill + allocation_id unique index).
    // V1-RMD-266: and again for migration 142 (security.manage permission).
    // V1-RMD-283: and once more for migration 143 (manual_card_confirmations).
    // V12-MAP-001: and for migration 144 (yemeksepeti_product_mappings).
    // V12-ONL-001: and for migration 145 (yemeksepeti_webhook_inbox).
    // V12-ONL-002: and for migration 146 (processing columns on the same inbox table).
    // V12-ONL-004: and for migration 147 (catalog publications and their items).
    // V12-ONL-005: and for migration 148 (online availability states).
    // V12-REC-001: and for migration 149 (online order reconciliation retries).
    // V12-RMD-004: and for migration 150 (intake retry wait, one order per provider order).
    // V12-RMD-007: and for migration 151 (customer note scrubbed from online orders).
    // V12-OUI-003: and for migration 155 (online platform settings entered from the interface).
    // V12-ONL-009: and for migration 156 (per-platform order polling state).
    // V12-ONL-011: and for migration 157 (per-platform open/closed request).
    // V1-RMD-359: and for migration 158 (manual_card_confirmations decided-consistency constraint fix).
    // V14-CST-001: and for migration 159 (customer_data.profiles).
    // V14-CST-002: and for migration 160 (customer_data.anonymization_requests).
    // V14-ACC-001: and for migration 161 (customer_account.account_transactions).
    // V14-ACC-002: and for migration 162 (customer_account.balances / balance_snapshots).
    // V1-RMD-401: and for migration 163 (payments.take permission seed).
    // V1-RMD-440: and for migration 164 (customer_account.credit_terms).
    // V14-ACC-004: and for migration 165 (customer_account.account_payments / status history).
    // V14-ACC-009: and for migration 166 (customer_account.account_receipts).
    // And for migration 171 (invoicing seller profile and online order invoice drafts).
    // And for migration 172 (privacy anonymization jobs, checkpoints and events).
    // And for migration 173 (audit.audit_events partitioned by year).
    // And for migration 179 (stock item index on goods receipt items).
    // And for migration 180 (bill cancellation: partial uniqueness, reason columns).
    // And for migration 181 (bills.cancel permission seed).
    // And for migration 182 (payment reversal ledger, refunded payments keep the approved amount).
    // And for migration 183 (refund requests) and 184 (refund permissions seed).
    // And for migration 185 (shift refund allowance on cash sessions, approval mode on refund requests).
    // And for migration 186 (items and quantities a refund request pays back).
    // And for migration 187 (error events, their occurrences and the monitoring counters).
    // And for migration 191 (raw UI interaction log) and 192 (trace id column on it); 193 adds the printer profile column; 194 adds the table-wide clear guard on audit.audit_events; 195 adds the grant and delegation guards; 197 makes setting history immutable and bounds the logo table; 198 adds the acknowledgement columns on help requests; 199 keeps the push signing key as an envelope; 200 makes the pending hand-off note unique per waiter; 201 bounds the screensaver and display expiry rows and indexes two lookups; 202 adds the terminal key hash; 203 keeps every order and bill a merged table brought; 204 moves a table's status timestamp whenever its status changes; 196 seeds the waiter discount policy; 223 adds the receipt first-print columns to bills; 224 adds the date index on the daily balance records; 225 adds the invoiced customer retention class; 226 adds the terminal display name; 227 adds the Transfer stock movement type; 228 refuses nil table pointers; 229 marks lines added without a kitchen ticket; 230 seeds the permission to add them; 231 seeds the permission to open the drawer without a sale; 232 adds the bill free-text retention class; 233 lets the retention job replace a payment reversal reason; 234 adds the cash and table-movement retention classes and lets the job replace a cash ledger note; 235 records a card payment taken on a bank POS that is not connected, with its slip number; 236 and 237 follow it, and 238 (device session lock) is the last entry.
    private static readonly string[] LastEntryTables = ["device_sessions"];
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "alkaros-fnd004-" + Guid.NewGuid().ToString("N")[..8]);

    public ManifestTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void TheDeclaredPhaseBRangeMatchesTheRangeTheLoaderEnforces()
    {
        var range = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine("Fixtures", "order.json")))!["phaseBRange"]!;

        Assert.Equal(MigrationManifest.PhaseBMin, range["min"]!.GetValue<string>());
        Assert.Equal(MigrationManifest.PhaseBMax, range["max"]!.GetValue<string>());
    }

    [Fact]
    public void RuntimeManifestContainsOnlyImplementedMigrationPairs()
    {
        var manifest = MigrationManifest.Load(Path.Combine("Fixtures", "order.json"));

        Assert.Equal(237, manifest.Migrations.Count);
        Assert.Equal(RuntimeManifestIds, manifest.Migrations.Select(entry => entry.Id));
        Assert.Equal(
            FirstEntryTables,
            manifest.Migrations[0].Tables);
        Assert.Equal(LastEntryTables, manifest.Migrations[^1].Tables);
    }

    [Fact]
    public void ExtensionConsumerAndOwnershipAssertionRemainStrictlyOrdered()
    {
        var manifest = MigrationManifest.Load(Path.Combine("Fixtures", "order.json"));

        var migrations = manifest.Migrations.ToList();
        var catalogIndex = migrations.FindIndex(entry => entry.Id == "007");
        var ownershipAssertionIndex = migrations.FindIndex(entry => entry.Id == "012");

        Assert.True(catalogIndex >= 0);
        Assert.True(ownershipAssertionIndex > catalogIndex);
    }

    [Fact]
    public void ManifestLoadsWhenPositionsAreComplete()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry("001", MigrationManifest.PhaseA, "stores"),
            Entry("031", MigrationManifest.PhaseB, "invoices"));

        var manifest = MigrationManifest.Load(path);

        Assert.Equal(2, manifest.Migrations.Count);
    }

    [Fact]
    public void ManifestRejectsDuplicatePosition()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry("001", MigrationManifest.PhaseA, "stores"),
            Entry("001", MigrationManifest.PhaseA, "users"));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("Duplicate", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsPhaseAIdOutsideItsRange()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry("031", MigrationManifest.PhaseA, "stores"));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("outside range", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsPhaseBIdOutsideItsRange()
    {
        // One past PhaseBMax, whatever that currently is - a literal here
        // has twice become a real migration (098 in V1-RMD-157, 099 in
        // V1-WTR-012) and silently stopped testing what it claimed to.
        var onePastMax = (int.Parse(MigrationManifest.PhaseBMax, System.Globalization.CultureInfo.InvariantCulture) + 1)
            .ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry(onePastMax, MigrationManifest.PhaseB, "invoices"));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("outside range", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsNonZeroPaddedPosition()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry("1", MigrationManifest.PhaseA, "stores"));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("three-digit", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsPhaseAEntryWithoutTables()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            new MigrationManifestEntry("001", MigrationManifest.PhaseA, [], []));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("at least one table", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsEmptyPhaseBEntry()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            new MigrationManifestEntry("031", MigrationManifest.PhaseB, [], []));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("deferred constraint", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsEmptyDeferredConstraint()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            new MigrationManifestEntry("031", MigrationManifest.PhaseB, [], [""]));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("empty deferred constraint", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsDescendingPositions()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            Entry("002", MigrationManifest.PhaseA, "printers"),
            Entry("001", MigrationManifest.PhaseA, "stores"));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("strictly ascending", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsInvalidPhase()
    {
        var path = TestMigrationSet.WriteManifest(_directory,
            new MigrationManifestEntry("001", "C", ["stores"], []));

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("Invalid phase", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsMalformedJson()
    {
        var path = Path.Combine(_directory, "order.json");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{ not json");

        Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
    }

    [Fact]
    public void ManifestRejectsUnsupportedVersion()
    {
        var path = Path.Combine(_directory, "order.json");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{\"version\":2,\"migrations\":[]}");

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("version 2", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestRejectsEmptyMigrationList()
    {
        var path = Path.Combine(_directory, "order.json");
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{\"version\":1,\"migrations\":[]}");

        var ex = Assert.Throws<MigrationManifestException>(() => MigrationManifest.Load(path));
        Assert.Contains("at least one migration", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManifestLoadThrowsWhenFileIsMissing()
    {
        Assert.Throws<MigrationManifestException>(() =>
            MigrationManifest.Load(Path.Combine(_directory, "missing.json")));
    }

    private static MigrationManifestEntry Entry(string id, string phase, string table)
        => new(id, phase, [table], []);
}
