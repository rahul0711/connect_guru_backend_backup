using Connect_Guru.DTOs.Loyalty;
using Connect_Guru.Models.Loyalty;
using MySql.Data.MySqlClient;
using static Connect_Guru.Services.Loyalty.LoyaltyDb;
using static Connect_Guru.Services.Loyalty.LoyaltyLedger;

namespace Connect_Guru.Services.Loyalty
{
    /// <summary>Support tickets (PDF p.8 "customer notification / support"). FAQ & chatbot are on hold.</summary>
    public class SupportService
    {
        public static readonly string[] Categories = { "Points", "Rollback", "Redemption", "Settlement", "Account", "General" };
        public static readonly string[] Priorities = { "Low", "Normal", "High" };

        private readonly LoyaltyDb _db;
        private readonly NotificationService _notify;

        public SupportService(LoyaltyDb db, NotificationService notify)
        {
            _db = db; _notify = notify;
        }

        private const string TicketSelect = @"
            SELECT k.*, u.FullName AS UserName, u.PhoneNumber AS UserPhone, b.BusinessName, t.TxnRef, rd.RedemptionRef,
                   (SELECT COUNT(*) FROM SupportTicketMessages m WHERE m.SupportTicketId = k.SupportTicketId) AS MessageCount
            FROM SupportTickets k
            INNER JOIN Users u ON u.UserId = k.UserId
            LEFT JOIN Businesses b ON b.BusinessId = k.BusinessId
            LEFT JOIN RewardTransactions t ON t.RewardTransactionId = k.RewardTransactionId
            LEFT JOIN Redemptions rd ON rd.RedemptionId = k.RedemptionId";

        public static SupportTicket MapTicket(MySqlDataReader r) => new()
        {
            SupportTicketId = L(r, "SupportTicketId"), TicketRef = S(r, "TicketRef"), UserId = I(r, "UserId"), UserName = SN(r, "UserName"),
            UserPhone = SN(r, "UserPhone"), BusinessId = IN(r, "BusinessId"), BusinessName = SN(r, "BusinessName"),
            RewardTransactionId = LN(r, "RewardTransactionId"), TxnRef = SN(r, "TxnRef"), RedemptionId = LN(r, "RedemptionId"),
            RedemptionRef = SN(r, "RedemptionRef"), Category = S(r, "Category"), Subject = S(r, "Subject"), Status = S(r, "Status"),
            Priority = S(r, "Priority"), AssignedToUserId = IN(r, "AssignedToUserId"), CreatedAt = T(r, "CreatedAt"),
            UpdatedAt = T(r, "UpdatedAt"), ClosedAt = TN(r, "ClosedAt"), MessageCount = I(r, "MessageCount"),
        };

        private static async Task<List<SupportTicketMessage>> MessagesAsync(MySqlConnection conn, long ticketId) =>
            await ListAsync(conn, null, @"SELECT m.*, u.FullName AS SenderName FROM SupportTicketMessages m
                LEFT JOIN Users u ON u.UserId = m.SenderUserId WHERE m.SupportTicketId = @T ORDER BY m.CreatedAt, m.SupportTicketMessageId",
                r => new SupportTicketMessage
                {
                    SupportTicketMessageId = L(r, "SupportTicketMessageId"), SupportTicketId = L(r, "SupportTicketId"),
                    SenderUserId = IN(r, "SenderUserId"), SenderName = SN(r, "SenderName"), SenderType = S(r, "SenderType"),
                    Message = S(r, "Message"), AttachmentUrl = SN(r, "AttachmentUrl"), CreatedAt = T(r, "CreatedAt"),
                }, ("@T", ticketId));

        public static TicketDto ToDto(SupportTicket k, int? viewerUserId) => new()
        {
            TicketRef = k.TicketRef, Category = k.Category, Subject = k.Subject, Status = k.Status, Priority = k.Priority,
            TxnRef = k.TxnRef, RedemptionRef = k.RedemptionRef, BusinessName = k.BusinessName, MessageCount = k.MessageCount,
            CreatedAt = k.CreatedAt, UpdatedAt = k.UpdatedAt, ClosedAt = k.ClosedAt,
            Messages = k.Messages.Count == 0 ? null : k.Messages.Select(m => new TicketMessageDto
            {
                SenderType = m.SenderType, SenderName = m.SenderType == "Admin" ? "Connect Guru Support" : m.SenderName, Message = m.Message,
                IsMine = viewerUserId.HasValue && m.SenderUserId == viewerUserId, CreatedAt = m.CreatedAt,
            }).ToList(),
        };

        // ── customer / merchant ──────────────────────────────────────────────────

        public async Task<TicketDto> CreateAsync(int userId, CreateTicketRequestDto dto)
        {
            var category = Categories.FirstOrDefault(c => string.Equals(c, dto.Category, StringComparison.OrdinalIgnoreCase)) ?? "General";
            var subject = (dto.Subject ?? "").Trim();
            var message = (dto.Message ?? "").Trim();
            if (subject.Length == 0 || message.Length == 0) throw LoyaltyException.BadRequest("Subject and message are required.");

            var id = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var now = await NowAsync(conn, tx);
                int? businessId = null;
                if (dto.AsMerchant)
                {
                    var b = await ScalarAsync(conn, tx, "SELECT BusinessId FROM Businesses WHERE OwnerUserId = @U ORDER BY BusinessId LIMIT 1", ("@U", userId));
                    if (b == null) throw LoyaltyException.BadRequest("You don't have a business registered.");
                    businessId = Convert.ToInt32(b);
                }
                long? txnId = null, redId = null;
                if (!string.IsNullOrWhiteSpace(dto.TxnRef))
                {
                    var o = await ScalarAsync(conn, tx, @"SELECT RewardTransactionId FROM RewardTransactions WHERE TxnRef = @R
                        AND (UserId = @U OR BusinessId = @B)", ("@R", dto.TxnRef.Trim()), ("@U", userId), ("@B", businessId ?? -1));
                    txnId = o == null ? throw LoyaltyException.NotFound("Claim reference not found.") : Convert.ToInt64(o);
                }
                if (!string.IsNullOrWhiteSpace(dto.RedemptionRef))
                {
                    var o = await ScalarAsync(conn, tx, "SELECT RedemptionId FROM Redemptions WHERE RedemptionRef = @R AND UserId = @U",
                        ("@R", dto.RedemptionRef.Trim()), ("@U", userId));
                    redId = o == null ? throw LoyaltyException.NotFound("Redemption reference not found.") : Convert.ToInt64(o);
                }
                var open = Convert.ToInt32(await ScalarAsync(conn, tx, "SELECT COUNT(*) FROM SupportTickets WHERE UserId = @U AND Status IN ('Open','InProgress')", ("@U", userId)));
                if (open >= 10) throw LoyaltyException.TooMany("You already have 10 open tickets. Please wait for a reply.");

                var tid = await InsertAsync(conn, tx, @"INSERT INTO SupportTickets (TicketRef, UserId, BusinessId, RewardTransactionId, RedemptionId, Category, Subject, CreatedAt)
                                                       VALUES (@Ref, @U, @B, @T, @R, @C, @S, @Now)",
                    ("@Ref", NewRef("TK", now)), ("@U", userId), ("@B", businessId), ("@T", txnId), ("@R", redId), ("@C", category),
                    ("@S", subject.Length > 200 ? subject[..200] : subject), ("@Now", now));
                await ExecAsync(conn, tx, "INSERT INTO SupportTicketMessages (SupportTicketId, SenderUserId, SenderType, Message, CreatedAt) VALUES (@T, @U, @ST, @M, @Now)",
                    ("@T", tid), ("@U", userId), ("@ST", businessId.HasValue ? "Merchant" : "Customer"), ("@M", message), ("@Now", now));
                return tid;
            });
            return (await GetAsync(id, userId))!;
        }

        public async Task<List<TicketDto>> ListMineAsync(int userId)
        {
            await using var conn = await _db.OpenAsync();
            return (await ListAsync(conn, null, TicketSelect + " WHERE k.UserId = @U ORDER BY k.UpdatedAt DESC LIMIT 100", MapTicket, ("@U", userId)))
                .Select(k => ToDto(k, userId)).ToList();
        }

        private async Task<TicketDto?> GetAsync(long id, int userId)
        {
            await using var conn = await _db.OpenAsync();
            var k = await FirstAsync(conn, null, TicketSelect + " WHERE k.SupportTicketId = @Id AND k.UserId = @U", MapTicket, ("@Id", id), ("@U", userId));
            if (k == null) return null;
            k.Messages = await MessagesAsync(conn, k.SupportTicketId);
            return ToDto(k, userId);
        }

        public async Task<TicketDto?> GetMineAsync(string ticketRef, int userId)
        {
            await using var conn = await _db.OpenAsync();
            var id = await ScalarAsync(conn, null, "SELECT SupportTicketId FROM SupportTickets WHERE TicketRef = @R AND UserId = @U", ("@R", ticketRef), ("@U", userId));
            return id == null ? null : await GetAsync(Convert.ToInt64(id), userId);
        }

        public async Task<TicketDto> ReplyAsUserAsync(string ticketRef, int userId, string message)
        {
            message = (message ?? "").Trim();
            if (message.Length == 0) throw LoyaltyException.BadRequest("Message is required.");
            var id = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var k = await FirstAsync(conn, tx, "SELECT SupportTicketId, Status, BusinessId FROM SupportTickets WHERE TicketRef = @R AND UserId = @U FOR UPDATE",
                    r => new { Id = L(r, "SupportTicketId"), Status = S(r, "Status"), Biz = IN(r, "BusinessId") }, ("@R", ticketRef), ("@U", userId))
                    ?? throw LoyaltyException.NotFound("Ticket not found.");
                if (k.Status == TicketStatus.Closed) throw LoyaltyException.Conflict("This ticket is closed. Please open a new one.");
                await ExecAsync(conn, tx, "INSERT INTO SupportTicketMessages (SupportTicketId, SenderUserId, SenderType, Message) VALUES (@T, @U, @ST, @M)",
                    ("@T", k.Id), ("@U", userId), ("@ST", k.Biz.HasValue ? "Merchant" : "Customer"), ("@M", message));
                // a customer reply re-opens a resolved ticket
                await ExecAsync(conn, tx, "UPDATE SupportTickets SET Status = IF(Status = 'Resolved', 'Open', Status), UpdatedAt = NOW() WHERE SupportTicketId = @T", ("@T", k.Id));
                return k.Id;
            });
            return (await GetAsync(id, userId))!;
        }

        // ── admin ───────────────────────────────────────────────────────────────

        public async Task<(List<SupportTicket> Items, int Total, Dictionary<string, int> Counts)> AdminListAsync(string? status, string? q, int page, int pageSize)
        {
            await using var conn = await _db.OpenAsync();
            var where = " WHERE 1=1";
            var ps = new List<(string, object?)>();
            if (!string.IsNullOrEmpty(status)) { where += " AND k.Status = @S"; ps.Add(("@S", status)); }
            if (!string.IsNullOrWhiteSpace(q)) { where += " AND (k.Subject LIKE @Q OR k.TicketRef LIKE @Q OR u.FullName LIKE @Q OR u.PhoneNumber LIKE @Q)"; ps.Add(("@Q", Like(q))); }
            var total = Convert.ToInt32(await ScalarAsync(conn, null, "SELECT COUNT(*) FROM SupportTickets k INNER JOIN Users u ON u.UserId = k.UserId" + where, ps.ToArray()));
            var items = await ListAsync(conn, null, TicketSelect + where +
                $" ORDER BY FIELD(k.Status,'Open','InProgress','Resolved','Closed'), FIELD(k.Priority,'High','Normal','Low'), k.UpdatedAt DESC LIMIT {pageSize} OFFSET {(page - 1) * pageSize}",
                MapTicket, ps.ToArray());
            var counts = (await ListAsync(conn, null, "SELECT Status, COUNT(*) AS C FROM SupportTickets GROUP BY Status", r => (S(r, "Status"), I(r, "C"))))
                .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);
            counts[""] = counts.Values.Sum();
            return (items, total, counts);
        }

        public async Task<SupportTicket?> AdminGetAsync(string ticketRef)
        {
            await using var conn = await _db.OpenAsync();
            var k = await FirstAsync(conn, null, TicketSelect + " WHERE k.TicketRef = @R", MapTicket, ("@R", ticketRef));
            if (k != null) k.Messages = await MessagesAsync(conn, k.SupportTicketId);
            return k;
        }

        public async Task AdminReplyAsync(string ticketRef, int adminUserId, string message, string? newStatus)
        {
            message = (message ?? "").Trim();
            if (message.Length == 0) throw LoyaltyException.BadRequest("Write a reply first.");
            if (message.Length > 4000) throw LoyaltyException.BadRequest("Reply can be at most 4,000 characters.");
            if (newStatus != null && !TicketStatus.All.Contains(newStatus)) throw LoyaltyException.BadRequest("Unknown status.");
            var (userId, subject) = await _db.InTransactionAsync(async (conn, tx) =>
            {
                var k = await FirstAsync(conn, tx, "SELECT SupportTicketId, UserId, Subject, Status FROM SupportTickets WHERE TicketRef = @R FOR UPDATE",
                    r => new { Id = L(r, "SupportTicketId"), User = I(r, "UserId"), Subject = S(r, "Subject") }, ("@R", ticketRef))
                    ?? throw LoyaltyException.NotFound("Ticket not found.");
                await ExecAsync(conn, tx, "INSERT INTO SupportTicketMessages (SupportTicketId, SenderUserId, SenderType, Message) VALUES (@T, @U, 'Admin', @M)",
                    ("@T", k.Id), ("@U", adminUserId), ("@M", message));
                var st = newStatus ?? TicketStatus.InProgress;
                await ExecAsync(conn, tx, @"UPDATE SupportTickets SET Status = @S, AssignedToUserId = COALESCE(AssignedToUserId, @U), UpdatedAt = NOW(),
                                            ClosedAt = IF(@S = 'Closed', NOW(), NULL) WHERE SupportTicketId = @T",
                    ("@S", st), ("@U", adminUserId), ("@T", k.Id));
                return (k.User, k.Subject);
            });
            await _notify.NotifyAsync(userId, "Support replied to your ticket", $"“{subject}”: {(message.Length > 120 ? message[..120] + "…" : message)}",
                "SupportReply", "SupportTicket", null);
        }

        public async Task AdminSetStatusAsync(string ticketRef, string status, string? priority, int adminUserId, string? ip)
        {
            if (!TicketStatus.All.Contains(status)) throw LoyaltyException.BadRequest("Unknown status.");
            if (priority != null && !Priorities.Contains(priority)) throw LoyaltyException.BadRequest("Unknown priority.");
            await _db.InTransactionAsync(async (conn, tx) =>
            {
                if (await ExecAsync(conn, tx, @"UPDATE SupportTickets SET Status = @S, Priority = COALESCE(@P, Priority), UpdatedAt = NOW(),
                        ClosedAt = IF(@S = 'Closed', COALESCE(ClosedAt, NOW()), NULL) WHERE TicketRef = @R",
                        ("@S", status), ("@P", priority), ("@R", ticketRef)) == 0)
                    throw LoyaltyException.NotFound("Ticket not found.");
                await AuditAsync(conn, tx, adminUserId, "Admin", "Ticket.Status", "SupportTicket", ticketRef, null, new { status, priority }, ip);
            });
        }
    }

    /// <summary>Push tokens for future push notifications (in-app Notifications keep working without them).</summary>
    public class DeviceService
    {
        private readonly LoyaltyDb _db;
        public DeviceService(LoyaltyDb db) { _db = db; }

        public async Task RegisterAsync(int userId, string platform, string token)
        {
            await using var conn = await _db.OpenAsync();
            await ExecAsync(conn, null, @"INSERT INTO UserDevices (UserId, Platform, PushToken) VALUES (@U, @P, @T)
                ON DUPLICATE KEY UPDATE UserId = @U, Platform = @P, LastSeenAt = NOW()", ("@U", userId), ("@P", platform), ("@T", token.Trim()));
        }

        public async Task UnregisterAsync(int userId, string token)
        {
            await using var conn = await _db.OpenAsync();
            await ExecAsync(conn, null, "DELETE FROM UserDevices WHERE PushToken = @T AND UserId = @U", ("@T", token.Trim()), ("@U", userId));
        }
    }
}
