using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace ClaimsWorkbench.Api.Infrastructure;

public static class SeedData
{
    public static readonly IReadOnlyList<string> Adjusters =
    [
        "Priya Nair",
        "Oliver Grant",
        "Hannah Weber",
        "Camille Laurent",
        "Marcus Tan",
        "Claire Bennett"
    ];

    public static void Initialize(SqliteConnectionFactory factory, AppStorageOptions options)
    {
        using var conn = factory.CreateConnection();
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = DatabaseSchema.CreateTablesSql;
            cmd.ExecuteNonQuery();
        }

        using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(1) FROM Claims;";
            var existing = Convert.ToInt64(countCmd.ExecuteScalar());
            if (existing > 0)
                return;
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;

        using var tx = conn.BeginTransaction();

        // Policies across all 6 markets (Motor & Property)
        var policies = new (string Id, string Num, string Mkt, string Lob, string Cur, long Limit, long Ded, string Status, int StartOff, int EndOff, string Insured, string Tier)[]
        {
            ("pol-uk-01", "PY-UK-MTR-44821", "UK", "Motor", "GBP", 6_500_000, 50_000, "Active", -210, 155, "Alistair Finch", "Comprehensive Plus"),
            ("pol-uk-02", "PY-UK-PRP-19044", "UK", "Property", "GBP", 45_000_000, 250_000, "Active", -120, 245, "Bramwell Estates Ltd", "Commercial Buildings"),
            ("pol-us-01", "PY-US-MTR-77312", "US", "Motor", "USD", 10_000_000, 100_000, "Active", -300, 65, "Elena Morales", "Premier Auto"),
            ("pol-us-02", "PY-US-PRP-88401", "US", "Property", "USD", 60_000_000, 500_000, "Active", -90, 275, "Harborview Logistics LLC", "All-Risk Property"),
            ("pol-de-01", "PY-DE-MTR-31208", "DE", "Motor", "EUR", 8_000_000, 75_000, "Active", -180, 185, "Stefan Richter", "Vollkasko Select"),
            ("pol-de-02", "PY-DE-PRP-55910", "DE", "Property", "EUR", 35_000_000, 200_000, "Active", -60, 305, "Alpenwerk GmbH", "Industrial Property"),
            ("pol-fr-01", "PY-FR-MTR-20455", "FR", "Motor", "EUR", 5_500_000, 45_000, "Active", -140, 225, "Sophie Dubois", "Tous Risques"),
            ("pol-fr-02", "PY-FR-PRP-64123", "FR", "Property", "EUR", 25_000_000, 150_000, "Active", -250, 115, "Atelier Lumiere SAS", "Property Shield"),
            ("pol-sg-01", "PY-SG-MTR-91007", "SG", "Motor", "SGD", 12_000_000, 120_000, "Active", -110, 255, "Daniel Lim", "Executive Motor"),
            ("pol-sg-02", "PY-SG-PRP-92018", "SG", "Property", "SGD", 50_000_000, 300_000, "Active", -200, 165, "Meridian Retail Pte", "Commercial Fire & Flood"),
            ("pol-au-01", "PY-AU-MTR-40119", "AU", "Motor", "AUD", 7_500_000, 80_000, "Active", -170, 195, "Lachlan Reid", "Comprehensive Fleet"),
            ("pol-au-02", "PY-AU-PRP-40928", "AU", "Property", "AUD", 40_000_000, 250_000, "Active", -80, 285, "Coastal Living Pty Ltd", "Storm & Strata Cover")
        };

        foreach (var p in policies)
        {
            Exec(conn, tx,
                "INSERT INTO Policies (Id, PolicyNumber, Market, LineOfBusiness, Currency, CoverageLimitMinor, DeductibleMinor, Status, EffectiveFrom, EffectiveTo, InsuredName, CoverageTier) VALUES (@id,@num,@mkt,@lob,@cur,@lim,@ded,@st,@ef,@et,@ins,@tier);",
                ("@id", p.Id), ("@num", p.Num), ("@mkt", p.Mkt), ("@lob", p.Lob), ("@cur", p.Cur),
                ("@lim", p.Limit), ("@ded", p.Ded), ("@st", p.Status),
                ("@ef", today.AddDays(p.StartOff).ToString("yyyy-MM-dd")),
                ("@et", today.AddDays(p.EndOff).ToString("yyyy-MM-dd")),
                ("@ins", p.Insured), ("@tier", p.Tier));
        }

        // Claimants
        var claimants = new (string Id, string Name, string Email, string Phone, string Lang, string City)[]
        {
            ("clm-01", "Alistair Finch", "a.finch@example.co.uk", "+44 20 7946 0192", "en-GB", "London"),
            ("clm-02", "Bramwell Estates Ltd", "claims@bramwellestates.co.uk", "+44 161 496 0421", "en-GB", "Manchester"),
            ("clm-03", "Elena Morales", "elena.morales@example.com", "+1 415 555 0148", "en-US", "San Francisco"),
            ("clm-04", "Harborview Logistics LLC", "risk@harborviewlog.com", "+1 312 555 0199", "en-US", "Chicago"),
            ("clm-05", "Stefan Richter", "s.richter@example.de", "+49 89 55501234", "de-DE", "Munich"),
            ("clm-06", "Alpenwerk GmbH", "schaden@alpenwerk.de", "+49 30 55508877", "de-DE", "Berlin"),
            ("clm-07", "Sophie Dubois", "sophie.dubois@example.fr", "+33 1 42 68 53 00", "fr-FR", "Paris"),
            ("clm-08", "Atelier Lumiere SAS", "gestion@atelierlumiere.fr", "+33 4 72 11 22 33", "fr-FR", "Lyon"),
            ("clm-09", "Daniel Lim", "daniel.lim@example.sg", "+65 6555 0172", "en-SG", "Singapore"),
            ("clm-10", "Meridian Retail Pte", "ops@meridianretail.sg", "+65 6555 0811", "en-SG", "Singapore"),
            ("clm-11", "Lachlan Reid", "lachlan.reid@example.com.au", "+61 2 9555 0134", "en-AU", "Sydney"),
            ("clm-12", "Coastal Living Pty Ltd", "claims@coastalliving.com.au", "+61 7 3555 0190", "en-AU", "Brisbane")
        };

        foreach (var c in claimants)
        {
            Exec(conn, tx,
                "INSERT INTO Claimants (Id, FullName, Email, Phone, PreferredLanguage, City) VALUES (@id,@n,@e,@p,@l,@c);",
                ("@id", c.Id), ("@n", c.Name), ("@e", c.Email), ("@p", c.Phone), ("@l", c.Lang), ("@c", c.City));
        }

        // Partner repairers across all 6 markets
        var repairers = new (string Id, string Name, string Mkt, string Spec, string Email, string Tier, string Phone)[]
        {
            ("rep-uk-01", "Thames Precision Bodyworks", "UK", "Motor", "desk@thamesbodyworks.co.uk", "Preferred", "+44 20 7946 0881"),
            ("rep-uk-02", "Albion Restoration Group", "UK", "Property", "dispatch@albionrestore.co.uk", "Preferred", "+44 161 496 0900"),
            ("rep-us-01", "Bayfront Collision Center", "US", "Motor", "estimates@bayfrontcollision.com", "Preferred", "+1 415 555 0821"),
            ("rep-us-02", "Midwest Structural Recovery", "US", "Property", "intake@midwestrecovery.com", "Standard", "+1 312 555 0734"),
            ("rep-de-01", "Isar Karosserie Zentrum", "DE", "Motor", "service@isarkarosserie.de", "Preferred", "+49 89 55509912"),
            ("rep-de-02", "Spree BauSanierung GmbH", "DE", "Property", "notfall@spreebau.de", "Standard", "+49 30 55503320"),
            ("rep-fr-01", "Garage Seine Prestige", "FR", "Motor", "sinistres@seineprestige.fr", "Preferred", "+33 1 42 68 59 10"),
            ("rep-fr-02", "Rhone Habitat Experts", "FR", "Property", "atelier@rhonehabitat.fr", "Standard", "+33 4 72 11 45 90"),
            ("rep-sg-01", "LionCity Auto Care", "SG", "Motor", "claims@lioncityauto.sg", "Preferred", "+65 6555 0411"),
            ("rep-au-01", "Pacific Storm Builders", "AU", "Property", "jobs@pacificstorm.com.au", "Preferred", "+61 7 3555 0440"),
            ("rep-au-02", "Harbour City Smash Repairs", "AU", "Motor", "quotes@harbourcitysmash.com.au", "Standard", "+61 2 9555 0612")
        };

        foreach (var r in repairers)
        {
            Exec(conn, tx,
                "INSERT INTO Repairers (Id, Name, Market, Specialty, ContactEmail, SlaTier, Phone) VALUES (@id,@n,@m,@s,@e,@t,@p);",
                ("@id", r.Id), ("@n", r.Name), ("@m", r.Mkt), ("@s", r.Spec), ("@e", r.Email), ("@t", r.Tier), ("@p", r.Phone));
        }

        // Claims (14 realistic claims spanning all 6 markets, motor/property, SLA urgency, high exposure)
        var claims = new (
            string Id, string Num, string PolId, string ClmId, string? RepId, string Lob, string Mkt, string Cur,
            string Status, string Prio, string Adj, string Summary, string Loc,
            int IncOff, int RepOff, int SlaOff, long Gross, long Paid, long Rec, long Ded, int Ver
        )[]
        {
            ("c-1001", "CLM-2026-1001", "pol-uk-01", "clm-01", "rep-uk-01", "Motor", "UK", "GBP", "AwaitingRepairerQuote", "High", "Priya Nair", "Rear-end multi-vehicle collision on M25 junction 15; ADAS sensors and tailgate damaged.", "M25 J15, Surrey, UK", -11, -10, -1, 1_850_000, 0, 200_000, 50_000, 3),
            ("c-1002", "CLM-2026-1002", "pol-uk-02", "clm-02", "rep-uk-02", "Property", "UK", "GBP", "Escalated", "Critical", "Oliver Grant", "Mains water pipe burst flooded ground-floor server room and tenant lobby.", "Deansgate, Manchester, UK", -14, -13, -2, 8_400_000, 1_500_000, 0, 250_000, 4),
            ("c-1003", "CLM-2026-1003", "pol-us-01", "clm-03", "rep-us-01", "Motor", "US", "USD", "UnderReview", "High", "Priya Nair", "Intersection side-impact collision; driver-side curtain airbags deployed.", "Market St & 4th, San Francisco, CA", -5, -5, 2, 3_650_000, 0, 0, 100_000, 2),
            ("c-1004", "CLM-2026-1004", "pol-us-02", "clm-04", "rep-us-02", "Property", "US", "USD", "UnderReview", "Critical", "Marcus Tan", "Severe hailstorm punctured 18,000 sq ft warehouse membrane roof; active inventory exposure.", "Wacker Industrial Park, Chicago, IL", -7, -6, 1, 14_200_000, 2_000_000, 500_000, 500_000, 5),
            ("c-1005", "CLM-2026-1005", "pol-de-01", "clm-05", "rep-de-01", "Motor", "DE", "EUR", "AwaitingDocuments", "Medium", "Hannah Weber", "Parking garage scrape and headlight assembly damage; awaiting police protocol.", "Schwabing, Munich, DE", -8, -7, 4, 920_000, 0, 0, 75_000, 2),
            ("c-1006", "CLM-2026-1006", "pol-de-02", "clm-06", "rep-de-02", "Property", "DE", "EUR", "Approved", "High", "Hannah Weber", "Electrical panel short circuit caused smoke damage in CNC assembly bay.", "Adlershof, Berlin, DE", -19, -18, 6, 5_600_000, 1_200_000, 0, 200_000, 4),
            ("c-1007", "CLM-2026-1007", "pol-fr-01", "clm-07", "rep-fr-01", "Motor", "FR", "EUR", "New", "Medium", "Camille Laurent", "Windshield shatter and bonnet dent from fallen tree branch during storm.", "15e Arrondissement, Paris, FR", -2, -1, 5, 480_000, 0, 0, 45_000, 1),
            ("c-1008", "CLM-2026-1008", "pol-fr-02", "clm-08", "rep-fr-02", "Property", "FR", "EUR", "SettlementPending", "High", "Camille Laurent", "Basement seepage from blocked municipal storm drain damaged archival stock.", "Presqu'ile, Lyon, FR", -24, -22, 3, 2_900_000, 1_900_000, 0, 150_000, 6),
            ("c-1009", "CLM-2026-1009", "pol-sg-01", "clm-09", "rep-sg-01", "Motor", "SG", "SGD", "UnderReview", "High", "Marcus Tan", "EV battery enclosure scrape after road debris impact on PIE expressway.", "PIE Exit 26, Singapore", -4, -4, 2, 4_800_000, 0, 0, 120_000, 2),
            ("c-1010", "CLM-2026-1010", "pol-sg-02", "clm-10", null, "Property", "SG", "SGD", "New", "Critical", "Priya Nair", "Sprinkler head accidental discharge inside flagship retail store overnight.", "Orchard Road, Singapore", -1, -1, 0, 6_200_000, 0, 0, 300_000, 1),
            ("c-1011", "CLM-2026-1011", "pol-au-01", "clm-11", "rep-au-02", "Motor", "AU", "AUD", "Settled", "Low", "Claire Bennett", "Minor rear bumper collision in commercial carpark; third party admitted liability.", "Parramatta, Sydney, AU", -30, -29, 10, 640_000, 640_000, 480_000, 80_000, 5),
            ("c-1012", "CLM-2026-1012", "pol-au-02", "clm-12", "rep-au-01", "Property", "AU", "AUD", "AwaitingRepairerQuote", "High", "Claire Bennett", "Cyclone wind gust lifted facade cladding and damaged rooftop HVAC units.", "South Bank, Brisbane, AU", -9, -8, 1, 7_100_000, 0, 0, 250_000, 3),
            ("c-1013", "CLM-2026-1013", "pol-uk-01", "clm-01", "rep-uk-01", "Motor", "UK", "GBP", "Closed", "Low", "Oliver Grant", "Cracked wing mirror replacement from hit-and-run while parked.", "Richmond, London, UK", -45, -44, -10, 140_000, 140_000, 0, 50_000, 4),
            ("c-1014", "CLM-2026-1014", "pol-us-01", "clm-03", null, "Motor", "US", "USD", "Rejected", "Low", "Marcus Tan", "Duplicate submission for cosmetic wheel curb damage outside incident window.", "Oakland, CA", -16, -15, -5, 190_000, 0, 0, 100_000, 2)
        };

        foreach (var c in claims)
        {
            var created = now.AddDays(c.RepOff);
            var updated = now.AddHours(-Math.Max(2, Math.Abs(c.RepOff) * 3));
            Exec(conn, tx,
                """
                INSERT INTO Claims (
                    Id, ClaimNumber, PolicyId, ClaimantId, RepairerId, LineOfBusiness, Market, Currency,
                    Status, Priority, AssignedAdjuster, IncidentSummary, IncidentLocation,
                    IncidentDate, ReportedDate, SlaDueDate,
                    GrossReserveMinor, PaidToDateMinor, SubrogationRecoveryMinor, DeductibleMinor,
                    RowVersion, CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @id,@num,@pid,@cid,@rid,@lob,@mkt,@cur,
                    @st,@pri,@adj,@sum,@loc,
                    @idat,@rdat,@sdat,
                    @gr,@pd,@sr,@ded,
                    @ver,@cr,@up
                );
                """,
                ("@id", c.Id), ("@num", c.Num), ("@pid", c.PolId), ("@cid", c.ClmId),
                ("@rid", (object?)c.RepId ?? DBNull.Value),
                ("@lob", c.Lob), ("@mkt", c.Mkt), ("@cur", c.Cur),
                ("@st", c.Status), ("@pri", c.Prio), ("@adj", c.Adj),
                ("@sum", c.Summary), ("@loc", c.Loc),
                ("@idat", today.AddDays(c.IncOff).ToString("yyyy-MM-dd")),
                ("@rdat", today.AddDays(c.RepOff).ToString("yyyy-MM-dd")),
                ("@sdat", today.AddDays(c.SlaOff).ToString("yyyy-MM-dd")),
                ("@gr", c.Gross), ("@pd", c.Paid), ("@sr", c.Rec), ("@ded", c.Ded),
                ("@ver", c.Ver),
                ("@cr", created.ToString("O")), ("@up", updated.ToString("O")));

            // Initial FNOL event
            Exec(conn, tx,
                "INSERT INTO ClaimEvents (Id, ClaimId, EventType, Actor, Summary, MetadataJson, CreatedAtUtc) VALUES (@id,@cid,'ClaimCreated',@actor,@sum,@meta,@ts);",
                ("@id", $"evt-{c.Id}-1"), ("@cid", c.Id), ("@actor", "FNOL Intake Portal"),
                ("@sum", $"Claim {c.Num} registered ({c.Mkt} {c.Lob})."),
                ("@meta", JsonSerializer.Serialize(new { market = c.Mkt, currency = c.Cur, initialReserveMinor = c.Gross })),
                ("@ts", created.ToString("O")));

            // Seed valid step-by-step lifecycle events matching ClaimStateMachine rules
            var path = BuildValidStatusPath(c.Status);
            if (path.Length > 1)
            {
                var totalSpan = (updated - created).TotalMinutes;
                var stepCount = path.Length - 1;
                for (var i = 0; i < stepCount; i++)
                {
                    var from = path[i];
                    var to = path[i + 1];
                    var ts = created.AddMinutes(Math.Max(15, totalSpan * (i + 1) / (stepCount + 1)));
                    var isEscalation = to == "Escalated";
                    var eventType = isEscalation ? "Escalated" : "StatusChanged";
                    var reason = GetSeedTransitionReason(c.Id, from, to);
                    var summary = string.IsNullOrWhiteSpace(reason)
                        ? $"Status moved from {from} to {to}."
                        : $"Status moved from {from} to {to}: {reason}";

                    var meta = string.IsNullOrWhiteSpace(reason)
                        ? (object)new { fromStatus = from, toStatus = to }
                        : new { fromStatus = from, toStatus = to, reason };

                    Exec(conn, tx,
                        "INSERT INTO ClaimEvents (Id, ClaimId, EventType, Actor, Summary, MetadataJson, CreatedAtUtc) VALUES (@id,@cid,@et,@actor,@sum,@meta,@ts);",
                        ("@id", $"evt-{c.Id}-st-{i + 1}"), ("@cid", c.Id), ("@et", eventType),
                        ("@actor", c.Adj), ("@sum", summary),
                        ("@meta", JsonSerializer.Serialize(meta)),
                        ("@ts", ts.ToString("O")));
                }
            }
        }

        // Seed sample physical documents on disk so downloads work immediately
        SeedDocument(conn, tx, options, "doc-1001-1", "c-1001", "M25_rear_damage_assessment.txt", "text/plain", "Photos", "Verified", "Priya Nair",
            "Damage photo bundle index for CLM-2026-1001:\n- rear_bumper_01.jpg\n- adas_bracket_close.jpg\n- tailgate_alignment.jpg\n", now.AddDays(-8));
        SeedDocument(conn, tx, options, "doc-1002-1", "c-1002", "Deansgate_loss_adjuster_report.txt", "text/plain", "RepairEstimate", "Verified", "Oliver Grant",
            "Preliminary loss adjuster report — Bramwell Estates Ltd\nEstimated remediation: GBP 84,000\nServer room dehumidification initiated.\n", now.AddDays(-10));
        SeedDocument(conn, tx, options, "doc-1004-1", "c-1004", "NOAA_hail_swath_summary.txt", "text/plain", "Correspondence", "Verified", "Marcus Tan",
            "Verified 1.75-inch hail event at Wacker Industrial Park corridor. Roof inspection scheduled.\n", now.AddDays(-4));

        // Seed repairer communication threads (including one Failed outbound message for demo!)
        Exec(conn, tx,
            """
            INSERT INTO RepairerMessages (Id, ClaimId, RepairerId, Direction, Sender, Body, DeliveryStatus, AttemptCount, LastError, CreatedAtUtc, SentAtUtc)
            VALUES (@id,@cid,@rid,@dir,@sender,@body,@st,@att,@err,@cr,@sa);
            """,
            ("@id", "msg-1001-1"), ("@cid", "c-1001"), ("@rid", "rep-uk-01"),
            ("@dir", "Outbound"), ("@sender", "Priya Nair"),
            ("@body", "Please prioritize the ADAS calibration and tailgate quote for CLM-2026-1001. Claimant needs courtesy vehicle confirmation."),
            ("@st", "Sent"), ("@att", 1), ("@err", DBNull.Value),
            ("@cr", now.AddDays(-3).ToString("O")), ("@sa", now.AddDays(-3).AddSeconds(3).ToString("O")));

        Exec(conn, tx,
            """
            INSERT INTO RepairerMessages (Id, ClaimId, RepairerId, Direction, Sender, Body, DeliveryStatus, AttemptCount, LastError, CreatedAtUtc, SentAtUtc)
            VALUES (@id,@cid,@rid,@dir,@sender,@body,@st,@att,@err,@cr,@sa);
            """,
            ("@id", "msg-1001-2"), ("@cid", "c-1001"), ("@rid", "rep-uk-01"),
            ("@dir", "Inbound"), ("@sender", "Thames Precision Desk"),
            ("@body", "Vehicle inspected. OEM tailgate bracket is on 2-day backorder; itemized estimate will be uploaded by 17:00 GMT."),
            ("@st", "Sent"), ("@att", 1), ("@err", DBNull.Value),
            ("@cr", now.AddDays(-2).ToString("O")), ("@sa", now.AddDays(-2).ToString("O")));

        // Seed a dead-letter failed outbound message on c-1002 so reviewers immediately see resilience/retry UI!
        Exec(conn, tx,
            """
            INSERT INTO RepairerMessages (Id, ClaimId, RepairerId, Direction, Sender, Body, DeliveryStatus, AttemptCount, LastError, CreatedAtUtc, SentAtUtc)
            VALUES (@id,@cid,@rid,@dir,@sender,@body,@st,@att,@err,@cr,@sa);
            """,
            ("@id", "msg-1002-1"), ("@cid", "c-1002"), ("@rid", "rep-uk-02"),
            ("@dir", "Outbound"), ("@sender", "Oliver Grant"),
            ("@body", "Emergency authority approved for dehumidification deployment (up to GBP 15,000 interim). Please confirm crew ETA."),
            ("@st", "Failed"), ("@att", 3), ("@err", "Partner gateway returned HTTP 503 Service Unavailable after 3 attempts."),
            ("@cr", now.AddHours(-5).ToString("O")), ("@sa", DBNull.Value));

        Exec(conn, tx,
            """
            INSERT INTO OutboxMessages (Id, MessageType, AggregateId, PayloadJson, Status, AttemptCount, MaxAttempts, NextAttemptAtUtc, LastError, CreatedAtUtc, UpdatedAtUtc)
            VALUES (@id,'RepairerMessageDispatch',@agg,@payload,'DeadLetter',3,3,@next,@err,@cr,@up);
            """,
            ("@id", "obx-1002-1"), ("@agg", "msg-1002-1"),
            ("@payload", JsonSerializer.Serialize(new { claimId = "c-1002", messageId = "msg-1002-1", repairerId = "rep-uk-02", simulateFailure = false })),
            ("@next", now.AddHours(-4).ToString("O")),
            ("@err", "Partner gateway returned HTTP 503 Service Unavailable after 3 attempts."),
            ("@cr", now.AddHours(-5).ToString("O")), ("@up", now.AddHours(-4).ToString("O")));

        tx.Commit();
    }

    private static void SeedDocument(
        SqliteConnection conn,
        SqliteTransaction tx,
        AppStorageOptions options,
        string id,
        string claimId,
        string fileName,
        string contentType,
        string category,
        string scanStatus,
        string uploadedBy,
        string textContent,
        DateTime uploadedAt)
    {
        var bytes = Encoding.UTF8.GetBytes(textContent);
        var checksum = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var storageKey = $"{id}_{fileName}";
        var fullPath = Path.Combine(options.UploadsPath, storageKey);
        File.WriteAllBytes(fullPath, bytes);

        Exec(conn, tx,
            """
            INSERT INTO Documents (Id, ClaimId, FileName, ContentType, SizeBytes, Category, Sha256Checksum, ScanStatus, StorageKey, UploadedBy, UploadedAtUtc, ScannedAtUtc, ScanNote)
            VALUES (@id,@cid,@fn,@ct,@sz,@cat,@sha,@scan,@key,@up,@ts,@sts,@note);
            """,
            ("@id", id), ("@cid", claimId), ("@fn", fileName), ("@ct", contentType),
            ("@sz", bytes.LongLength), ("@cat", category), ("@sha", checksum), ("@scan", scanStatus),
            ("@key", storageKey), ("@up", uploadedBy), ("@ts", uploadedAt.ToString("O")),
            ("@sts", uploadedAt.AddSeconds(4).ToString("O")),
            ("@note", "Clean — verified by automated scanner."));
    }

    private static string[] BuildValidStatusPath(string targetStatus) => targetStatus switch
    {
        "New" => ["New"],
        "UnderReview" => ["New", "UnderReview"],
        "AwaitingDocuments" => ["New", "UnderReview", "AwaitingDocuments"],
        "AwaitingRepairerQuote" => ["New", "UnderReview", "AwaitingRepairerQuote"],
        "Escalated" => ["New", "UnderReview", "Escalated"],
        "Approved" => ["New", "UnderReview", "Approved"],
        "SettlementPending" => ["New", "UnderReview", "Approved", "SettlementPending"],
        "Settled" => ["New", "UnderReview", "Approved", "SettlementPending", "Settled"],
        "Closed" => ["New", "UnderReview", "Approved", "SettlementPending", "Settled", "Closed"],
        "Rejected" => ["New", "UnderReview", "Rejected"],
        _ => ["New"]
    };

    private static string? GetSeedTransitionReason(string claimId, string from, string to)
    {
        if (claimId == "c-1002" && to == "Escalated")
            return "Net reserve exceeds $75k USD adjuster authority threshold; escalated to Regional Claims Director.";
        if (to == "Rejected")
            return "Duplicate submission outside the policy incident window.";
        if (to == "Approved")
            return "Coverage verified and preliminary estimate approved within policy limit.";
        if (to == "AwaitingRepairerQuote")
            return "Assigned partner repairer asked for itemized estimate.";
        if (to == "AwaitingDocuments")
            return "Requested police protocol and supporting photos from claimant.";
        if (to == "SettlementPending")
            return "Payment instruction queued for claimant disbursement.";
        if (to == "Settled")
            return "Final settlement issued.";
        if (to == "Closed")
            return "Claim finalized and archived.";
        return null;
    }

    private static void Exec(SqliteConnection conn, SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }
}
