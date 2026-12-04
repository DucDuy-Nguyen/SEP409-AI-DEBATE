# Report 7: các hành vi BE đã xác nhận từ code

> Chỉ đọc code, không sửa. Nhánh `feat/competition-match-flow`, ngày 04/12/2026, working tree đang có (gồm cả phần chưa commit).
> Đường dẫn tính từ gốc repo. `CTS` = `Services/SystemService.BLL/Services/Competition/Implementations/CompetitionTournamentService.cs`,
> `DS` = `Services/SystemService.BLL/Services/Debate/Implementations/DebateService.cs`.
> Schema ở mục 4 lấy từ EF model thật (dựng `SystemDbContext` với provider SQL Server rồi đọc `Model`; không kết nối DB).

---

## 1. Luật hòa khi chốt kết quả trận giải

### 1a. Khi hai bên chênh ≤ 0.5
**Kết luận:** Code **không** dùng ngưỡng 0.5. Chỉ khi hai tổng điểm **bằng nhau tuyệt đối**, hệ thống trả lỗi **(2)**: HTTP 400, `code = BAD_REQUEST`. Kết quả không được lưu, bracket không đổi. Chênh 0.01 vẫn có người thắng. Code không có trạng thái Draw.

**Bằng chứng:** `CTS:1214-1218`, trong `FinalizeMatchAsync`
```csharp
// TIE check: Tie does not determine winner and does not advance bracket
if (proScore == conScore)
{
    return ApiResponse<object>.FailureResponse("Match resulted in a tie. Official winner cannot be determined without a score difference. BTC must adjust scores via OVERRIDE to resolve the tie.", CompetitionErrorCodes.BadRequest);
}
var winner = proScore > conScore ? proParticipant : conParticipant;   // CTS:1220
```
Ánh xạ HTTP: `Services/SystemService/Controllers/Competition/CompetitionHttpErrors.cs:45-48`. Mã `Forbidden` ra 403, `NotFound` ra 404, `Conflict` ra 409, các mã còn lại (gồm `BadRequest`) ra `controller.BadRequest` (400).

Phép kiểm tra này chạy sau cả 3 nhánh ACCEPT, OVERRIDE và MANUAL_FINALIZE. Vì vậy một ACCEPT có điểm AI hòa cũng bị chặn, và judge phải OVERRIDE với điểm khác.

Code không có enum hay trạng thái `Draw` cho kết quả. Chữ "Draw" duy nhất trong code là ô "bốc thăm" của bracket preview: `Services/SystemService.BLL/DTOs/Competition/Tournament/TournamentDtos.cs:9-10`, `CTS:642`.

**Mâu thuẫn:** Quy định thí sinh ghi hòa khi chênh ≤ 0.5, nhưng code chỉ coi bằng nhau là hòa và báo lỗi (xem 1b). HANDOVER 4.2 cũng ghi nhận nợ này: "hòa (chênh ≤ 0.5) đang báo lỗi thay vì xử hòa".

### 1b. Ngưỡng 0.5
**Kết luận:** Ngưỡng 0.5 **chỉ có trong văn bản quy định**, không có hằng số hay cấu hình nào trong code.

**Bằng chứng:**
- `Services/SystemService.BLL/Resources/Terms/participant.md:25`: "Hai bên chênh nhau không quá 0.5 điểm tổng thì trận được tính hòa."
- Tìm `0\.5|IsDraw|TieBreak` trong `Services/SystemService.BLL` và `Services/SystemService/Controllers`: không có kết quả liên quan đến chấm trận. Phép so sánh duy nhất là `proScore == conScore` (`CTS:1215`).

### 1c. Tie-break theo Relevance, bước "organizer quyết"
**Kết luận:** **Chưa code** cả hai.

**Bằng chứng:**
- Tìm `Relevance` trong `Services/SystemService.BLL` (*.cs): 0 file.
- Quy định có ghi: `participant.md:26`, "Ở vòng loại trực tiếp, nếu hòa thì bên có điểm Liên quan cao hơn thắng. Vẫn bằng nhau thì ban tổ chức quyết định."
- Code không có bước nào như vậy. Cách duy nhất hiện có là OVERRIDE với điểm khác, theo message ở `CTS:1217`.

### 1d. Judge ACCEPT / OVERRIDE
**Kết luận:**
- Endpoint: `POST /api/competitions/{competitionId}/matches/{matchId}/finalize`, body `FinalizeMatchRequest`.
- `decisionType` nhận `ACCEPT` (mặc định), `OVERRIDE` hoặc `MANUAL_FINALIZE`.
- **OVERRIDE và MANUAL_FINALIZE bắt buộc `decisionReason`.**
- OVERRIDE còn ghi một dòng AuditLog `MATCH_RESULT_OVERRIDDEN`.

**Bằng chứng:**
- Route:
  - `Services/SystemService/Controllers/Competition/CompetitionTournamentController.cs:11`: `[Route("api/competitions/{competitionId:int}")]`.
  - Cùng file, dòng 124-125: `[Authorize]`, `[HttpPost("matches/{matchId:int}/finalize")]`.
- DTO: `TournamentDtos.cs:160-166`, các trường `DecisionType = "ACCEPT"`, `DecisionReason`, `Scores` (RoundScoreInput), `WinnerMatchParticipantId`, `LegacyScores`.
- Danh sách decisionType: `CTS:1106-1110`, giá trị khác bị từ chối với message `"Invalid DecisionType. Must be ACCEPT, OVERRIDE, or MANUAL_FINALIZE."` (400).
- ACCEPT, `CTS:1124-1173`:
  - Yêu cầu `EvaluationStatus == "Completed"`, nếu không thì 409.
  - Không được gửi `scores`, nếu gửi thì 400.
  - Tổng điểm lấy từ điểm AI theo rubric, `Σ Score × Weight` (dòng 1167-1172). Nếu chưa có điểm AI theo rubric thì dùng `AIJudgement.OverallScorePro/Con` (dòng 1142-1157).
- OVERRIDE, `CTS:1175-1189`:
  ```csharp
  if (string.IsNullOrWhiteSpace(request?.DecisionReason))
      return ApiResponse<object>.FailureResponse("DecisionReason is required for OVERRIDE.");
  ```
  Điểm phải đủ mọi tổ hợp (round × participant × tiêu chí), mỗi ô trong khoảng 1–5 và tối đa 2 chữ số thập phân: `CTS:1391-1420`.
- MANUAL_FINALIZE, `CTS:1191-1205`: chỉ dùng được khi `EvaluationStatus` là `Failed` hoặc `TimedOut`, và cũng bắt buộc lý do.
- Audit của OVERRIDE: `CTS:1274-1297`, `Action = "MATCH_RESULT_OVERRIDDEN"`.
- Quyền:
  - Người tạo giải hoặc judge được gán cho trận: `CTS:1097-1098` (403).
  - Người chơi trong trận không được tự chấm: `CTS:1101-1102` (403).

**Ghi chú:** `WinnerMatchParticipantId` có trong DTO nhưng không dùng trong service. Người thắng chỉ tính từ điểm; tìm `WinnerMatchParticipantId` trong `Services/SystemService.BLL/Services` không có kết quả.

### 1e. Finalize 2 lần, ghi người thắng vào NextMatchId
**Kết luận:** Lần finalize thứ 2 **trả lỗi 409**, không idempotent. Người thắng được **thêm làm `MatchParticipant` mới của trận `NextMatchId`**: vị trí lẻ vào phe PRO, vị trí chẵn vào phe CON. Trận kế chuyển `Ready` khi đủ 2 bên.

**Bằng chứng:**
- Kiểm tra trạng thái, `CTS:1099-1100`: sau lần chốt đầu, trận là `Completed` nên lần sau ra 409.
  ```csharp
  if (competition.Status != "Ongoing" || match.Status != "Evaluating" || ...)
      return ApiResponse<object>.FailureResponse("Match is not ready for official review.", CompetitionErrorCodes.Conflict);
  ```
- Chặn trùng điểm judge, `CTS:1113-1114`: `"This match already has official scores."` (409).
- Toàn bộ chạy trong transaction `Serializable` và khóa giải trước khi đọc: `CTS:1091-1092`.
- `CompleteMatchAsync`, `CTS:1314-1338`:
  ```csharp
  next.Participants.Add(new MatchParticipant { Side = match.BracketPosition % 2 == 1 ? "PRO" : "CON",
      UserId = winner.UserId, TeamId = winner.TeamId, SeedNumber = winner.SeedNumber });
  if (next.Participants.Count == 2 && next.Status == "Scheduled") next.Status = "Ready";
  ```
  Ô ở trận kế đã có người, hoặc sai vòng/vị trí, thì trả `"Next match slot is invalid or occupied."` (409, dòng 1329-1333).
- Không có `NextMatchId` nghĩa là trận chung kết: giải chuyển `Completed` khi mọi trận khác đã xong (`CTS:1339-1352`).

### 1f. Forfeit (xử thua)
**Kết luận:** Có 3 đường xử thua, cả ba đều ghi `DecisionType = "FORFEIT"`, không có `FinalScore`, bên kia thắng và đi tiếp:
1. **Vắng mặt (tự động):** worker chạy mỗi phút. Sau `ScheduledAt + ForfeitAfterMinutes`, nếu **đúng một bên** đã check-in thì bên kia thua. Hai bên cùng vắng thì không xử gì, giám khảo quyết.
2. **Rời phòng khi trận đang diễn ra:** bấm rời phòng, hoặc mất kết nối quá 15 giây. Với trận đội, một thành viên rời là cả đội thua.
3. **Xử tay:** BTC hoặc judge của giải gọi endpoint forfeit, bắt buộc nhập lý do.

**Bằng chứng:**
- Lõi xử lý: `CTS:349-411` (`ForfeitCoreAsync`).
  - Ghi `CompleteMatchAsync(..., "FORFEIT", ...)` ở dòng 399; debate đang Waiting hoặc InProgress bị chuyển `Cancelled` (dòng 387-395).
  - Xử tay mà không có lý do thì trả `"Reason is required."` (dòng 355-356).
  - Người xử tay phải là owner hoặc judge (dòng 364-366).
  - Trận phải ở trạng thái `Ready` hoặc `Ongoing` (dòng 367-368).
- Vắng mặt:
  - `CTS:443-463` (`ProcessNoShowsAsync`), dòng 457: `if (state.ProReady == state.ConReady) continue; // both here (judge starts it) or both absent (judge decides)`.
  - Worker: `Services/SystemService/HostedServices/CompetitionNoShowWorker.cs:14` (`Interval = TimeSpan.FromMinutes(1)`), đăng ký ở `Services/SystemService/Program.cs:152`.
  - `ForfeitAfterMinutes`: mặc định 10, khoảng 1–120 (`Services/SystemService.BLL/Services/Competition/CompetitionStaff.cs:31-33`). Đặt ở cấp giải: `CompetitionService.cs:100-103`, `212`, `427-431`.
- Rời phòng:
  - `CTS:418-436` (`ForfeitLeavingPlayerAsync`, `requireRunningDebate: true`).
  - Bên gọi: `DS:894-901`. Trận chưa bắt đầu (Waiting) thì rời phòng không xử gì (`DS:903-905`).
  - Mất kết nối: `Services/SystemService/Hubs/DebateHub.cs:27` (`DisconnectGracePeriod = TimeSpan.FromSeconds(15)`), xử lý ở dòng 452-462.
- Endpoint xử tay: `CompetitionTournamentController.cs:107-108`, `POST api/competitions/{competitionId}/matches/{matchId}/forfeit`, body `ForfeitMatchRequest(ForfeitSide, Reason)` (`TournamentDtos.cs:41`).

### 1g. Đối chiếu FIN-01..FIN-13
**Kết luận:** Case hòa là **FIN-11**: OVERRIDE với cả hai bên 3.00 ở mọi ô, **expected HTTP 400 và message chứa "tie"**. Kết quả lần chạy lưu lại là Passed. Unit test trong `SystemService.Tests` không có case hòa.

**Bằng chứng:**
- `Tests/api/run_tests.py:962-965`:
  ```python
  neg["FIN-11"] = neg_case("FIN-11", {"decisionType": "OVERRIDE", "decisionReason": FIN_REASON, "scores": scores(cx, 3, 3)},
                           400, msg_has="tie", label="hai bên cùng 3.00 mọi ô: ")
  ```
- `Tests/api/results/FIN-01.json` … `FIN-13.json`: cả 13 file có `"status": "Passed"`.
- Phân công case trong fixture: `Tests/api/README.md:104-107`.
- Tìm `tie|TIE|resulted in a tie` trong `Services/SystemService.Tests`: 0 kết quả.

**Ghi chú:** FIN-11 kiểm tra đúng hành vi hiện tại của code (hòa thì báo lỗi), không kiểm tra luật trong quy định (≤ 0.5 tính hòa, tie-break theo Liên quan).

---

## 2. Thời gian chuẩn bị

### 2a. Practice với AI và phòng P2P tự do
**Kết luận:**
- **Chuẩn bị 60 giây trước mỗi lượt nói của người**, là hằng số ở **BE**. Lượt của AI không có thời gian chuẩn bị. Phòng luyện với AI được bỏ qua bước chuẩn bị.
- **Thời lượng mỗi lượt nói:** client gửi `TurnTimeLimitSeconds`. Giá trị ngoài khoảng 30–360 giây thì dùng mặc định **180 giây**, áp dụng cho cả AI practice lẫn P2P. Giá trị được lưu vào `DebateSessions.RoundDurationSeconds`.

**Bằng chứng:**
- `Services/SystemService.BLL/Common/Debate/DebatePreparation.cs`:
  - Dòng 9-13: "Every speaker gets a preparation minute before each of their turns … The AI speaks at once … An AI practice may skip it (POST /debate/{id}/skip-preparation)."
  - Dòng 17: `public const int Seconds = 60;`
  - Dòng 25: `TurnSecondsOf(session) => session.TurnPrepSeconds is >= 0 ? session.TurnPrepSeconds.Value : Seconds;`. Phòng thường có `TurnPrepSeconds = null` nên dùng 60.
- AI practice: `DS:200-204` (trong `CreateAiPracticeSessionAsync`, khai báo ở dòng 157), lưu ở dòng 217.
  ```csharp
  int timeLimit = request.TurnTimeLimitSeconds;
  if (timeLimit < 30 || timeLimit > 360) { timeLimit = 180; }
  ```
- P2P: `DS:359-363` (trong `CreateP2pSessionAsync`, khai báo ở dòng 331) dùng cùng logic, lưu ở dòng 374.
- Thứ tự ưu tiên khi đọc thời lượng lượt: `DS:46-49`.

### 2b. Competition: prep time đặt ở cấp nào
**Kết luận:** **Cả hai cấp.**
- Giải có giá trị mặc định cho mọi trận.
- Từng trận ghi đè được (`null` = theo giải).
- Thời gian ở cấp **trận bị khóa sau khi công bố đề** hoặc khi trận đã xong.
- Thời gian ở cấp **giải không bị khóa khi giải đang diễn ra**. Giải chỉ bị khóa khi `Completed`/`Cancelled`, đang bị admin khóa, hoặc đang chờ duyệt. Trận đã công bố đề thì giữ thời gian đã chốt lúc công bố.

| Cấp | Field API | Cột DB | Mặc định | Min–max |
|---|---|---|---|---|
| Giải | `matchPrepSeconds` | `Competitions.MatchPrepSeconds` | 300 | 60–900 |
| Giải | `matchTurnSeconds` | `Competitions.MatchTurnSeconds` | 180 | 60–600 |
| Giải | `matchTurnPrepSeconds` | `Competitions.MatchTurnPrepSeconds` | 60 | 0–300 |
| Trận | `prepSeconds` | `CompetitionMatches.PrepSeconds` (NULL) | theo giải | 60–900 |
| Trận | `turnSeconds` | `CompetitionMatches.TurnSeconds` (NULL) | theo giải | 60–600 |
| Trận | `turnPrepSeconds` | `CompetitionMatches.TurnPrepSeconds` (NULL) | theo giải | 0–300 |
| Phiên | (chép khi công bố) | `DebateSessions.TurnPrepSeconds`, `RoundDurationSeconds` | | |

**Bằng chứng:**
- Giới hạn: `CompetitionStaff.cs:36-51` (`MinPrepSeconds = 60`, `MaxPrepSeconds = 900`, `MinTurnSeconds = 60`, `MaxTurnSeconds = 600`, `MinTurnPrepSeconds = 0`, `MaxTurnPrepSeconds = 300`, `ValidateTiming`).
- Entity:
  - `Services/SystemService.DAL/Entities/Competition/Competition.cs:32-36` (`= 300`, `= 180`, `= 60`).
  - `Services/SystemService.DAL/Entities/Competition/CompetitionMatch.cs:19-24`, có ghi chú "Locked once the topic is revealed".
- Tạo và sửa giải:
  - `CompetitionService.cs:106` (validate), `213-215` (mặc định 300/180/60), `439-448` (PATCH validate), `591-603` (gán giá trị).
  - Điều kiện chặn sửa giải: `CompetitionService.cs:330-344`, gồm `Completed`/`Cancelled`, `IsBlocked` và `ApprovalStatus == Pending`.
- Đặt thời gian cho trận: `PUT /api/competitions/{competitionId}/matches/{matchId}/timing` (`CompetitionTournamentController.cs:83-84`), xử lý ở `CTS:742-780`. Người được đặt là owner hoặc judge của giải (dòng 752-754).
- Điều kiện khóa: `CTS:724-726`.
  ```csharp
  private static bool IsTimingLocked(CompetitionMatch match, DebateSession? session)
      => match.Status != "Scheduled" && match.Status != "Ready"
         || session != null && session.Status != SessionStatus.Waiting && session.Status != SessionStatus.Cancelled;
  ```
- SQL: `Scripts/SQL/20261203_MatchTiming.sql:9-12`, `Scripts/SQL/20261203_TurnPrepTiming.sql:9-10`.

### 2c. Luồng "cả hai bấm sẵn sàng rồi mới công bố đề"
**Kết luận:** **Đã code và đã commit** (commit `16f2380`, "reveal the match topic when every player is ready"). Có event **`MatchTopicRevealed`**.

**Không có event tên `MatchReadyChanged`.** Thay vào đó có `CompetitionMatchCheckIn` (mỗi lần có người sẵn sàng) và `CompetitionMatchBothReady` (khi đủ hai bên).

**Bằng chứng:**
- `DS:2303-2335` (`TryRevealTopicAsync`). Hàm chỉ chạy khi phiên `Waiting`, trận `Ready`, giải `Ongoing` và không bị khóa, và mọi người chơi đã check-in. Khi đó:
  - Phiên chuyển InProgress ngay.
  - Lượt 1 bắt đầu sau `prepSeconds`.
  - `roundDurationSeconds: turnSeconds * 2`.
- Event `"MatchTopicRevealed"`: `DS:2368-2382`, payload gồm `topicId`, `topicTitle`, `motion`, `revealedAt`, `preparationEndsAt`, `prepSeconds`, `turnSeconds`, `turnPrepSeconds`, `serverTime`.
- Check-in kích hoạt công bố, `CTS:322-336`:
  ```csharp
  await NotifyAsync("CompetitionMatchCheckIn", new { ... proReady, conReady, readyUserIds, totalPlayers });
  ...
  await NotifyAsync("CompetitionMatchBothReady", new { ... });
  // Ready is one-way. The last player ready reveals the topic (or the preparation does, if it comes later)
  if (response.ProReady && response.ConReady) await TryRevealAsync(match.DebateSessionId, ct);
  ```
- Trường hợp BTC chuẩn bị trận sau khi người chơi đã sẵn sàng: `CompetitionDebateBridgeService.cs:311`.
- Test: `Services/SystemService.Tests/Organizer/MatchRevealTests.cs:48` (`LastPlayerReady_RevealsTheTopic_AndStartsThePreparation`), `:76`, `:101` (`BeforeTheReveal_OnlyStaffSeeTheTopic`), `:132` (`MatchTiming_..._LockedAfterTheReveal`).

**Mâu thuẫn:**
- HANDOVER 4.1 ghi "chưa commit", nhưng git log đã có commit `16f2380`.
- HANDOVER 4.1 nhắc `MatchReadyChanged`, nhưng code dùng `CompetitionMatchCheckIn` và `CompetitionMatchBothReady`.

### 2d. Check-in mở từ 30 phút trước
**Kết luận:** Hằng số BE `CompetitionStaff.CheckInOpensBefore = 30 phút`. Check-in đóng ở `ScheduledAt + ForfeitAfterMinutes`.

**Bằng chứng:**
- `CompetitionStaff.cs:55`: `public static readonly TimeSpan CheckInOpensBefore = TimeSpan.FromMinutes(30);`
- Dùng tại `CTS:281-283` (`OpensAt = ScheduledAt - CheckInOpensBefore`, `Deadline = ScheduledAt + ForfeitAfterMinutes`). Message ở dòng 311 và 313.
- Endpoint: `POST api/competitions/{competitionId}/matches/{matchId}/check-in` (`CompetitionTournamentController.cs:97-98`).

---

## 3. Gói và thanh toán

### 3a. Nơi lưu số trận còn lại
**Kết luận:** Class `UserPackageEntitlement`, bảng **`UserPackageEntitlements`**. Số lượt còn lại nằm ở cột `RemainingUses`. Mỗi lần dùng hoặc hoàn lượt được ghi vào `PackageUsageTransactions`.

**Bằng chứng:**
- `Services/SystemService.DAL/Entities/Payment/UserPackageEntitlement.cs:9-20`:
  - `EntitlementId` (PK, long), `UserId`, `PackageId?`, `PaymentId?`.
  - `GrantSource` ("PAYOS | ADMIN_GRANT"), `EntitlementType` ("DEBATE_PASS | ORGANIZER_RIGHT").
  - `GrantedUses`, `RemainingUses`, `CompetitionScale` ("SMALL | MEDIUM | LARGE | null").
  - `PurchasedAt`, `ExpiresAt?`, `RowVersion`.
- `PackageUsageTransaction.cs:8-16`: `UsageId`, `EntitlementId`, `UserId`, `UsageType` ("AI_DEBATE_PASS | CREATE_COMPETITION"), `ReferenceType`, `ReferenceId`, `Status` ("CONSUMED | REFUNDED"), `CreatedAt`, `RefundedAt`.
- `ServicePackage.cs:8-17`: `PackageId`, `PackageCode`, `PackageName`, `PackageType` ("DEBATER | ORGANIZER"), `PriceVnd`, `GrantedUses`, `CompetitionScale`, `IsActive`.
- Bảng được tạo ở `Services/SystemService.DAL/Migrations/Scripts/20261128_RefactorPaymentToPackagesAndEntitlements.sql:16, 107, 137`.

### 3b. Các bảng liên quan payment
**Kết luận:**
- DbContext hiện có các bảng: `ServicePackages`, `UserPackageEntitlements`, `PackageUsageTransactions`, `AdminEntitlementGrants`, `PaymentTransactions`, `AiHintUsages`, cùng các bảng cũ **vẫn còn**: `Wallets`, `WalletTransactions`, `CreditPackages`, `CreditRules`, `RewardClaims`.
- `SubscriptionPlans`, `PlanBenefits`, `UserSubscriptions` **không có trong DbContext**. Chúng chỉ còn trong script tạo DB gốc `Scripts/SQL/AIDebate-V0.9.sql`.

**Bằng chứng:**
- `Services/SystemService.DAL/Context/SystemDbContext.cs:29-39`:
  ```csharp
  public DbSet<Entities.Payment.Wallet> Wallets ...                 // 29
  public DbSet<Entities.Payment.WalletTransaction> WalletTransactions ...   // 30
  public DbSet<Entities.Payment.AiHintUsage> AiHintUsages ...       // 31
  public DbSet<Entities.Payment.CreditPackage> CreditPackages ...   // 32
  public DbSet<Entities.Payment.PaymentTransaction> PaymentTransactions ... // 33
  public DbSet<Entities.Payment.CreditRule> CreditRules ...         // 34
  public DbSet<Entities.Payment.RewardClaim> RewardClaims ...       // 35
  public DbSet<Entities.Payment.ServicePackage> ServicePackages ... // 36
  public DbSet<Entities.Payment.UserPackageEntitlement> UserPackageEntitlements ... // 37
  public DbSet<Entities.Payment.PackageUsageTransaction> PackageUsageTransactions ... // 38
  public DbSet<Entities.Payment.AdminEntitlementGrant> AdminEntitlementGrants ...   // 39
  ```
- `AIDebate-V0.9.sql:846` (`CREATE TABLE SubscriptionPlans`), `:875` (`PlanBenefits`), `:909` (`UserSubscriptions`).
- Tìm `SubscriptionPlans|PlanBenefits|UserSubscriptions` trong *.cs và *.sql của repo: chỉ thấy trong `AIDebate-V0.9.sql`.
- `PaymentTransactions` vẫn có FK sang cả `CreditPackages` (`PackageId`) và `ServicePackages` (`ServicePackageId`), xem mục 4.

**Ghi chú:** Migration refactor không DROP các bảng ví/credit cũ. `DROP TABLE` trong `20261128120000_RefactorPaymentToPackagesAndEntitlements.cs:186-216` chỉ nằm ở `Down()`, cho 3 bảng mới.

### 3c. Kiểm tra role khi tạo đơn payOS, trừ lượt khi bắt đầu practice
**Kết luận:**
- Code **không có field `TargetRole`**. Role yêu cầu được suy ra từ `ServicePackage.PackageType`: gói `ORGANIZER` cần role Organizer, gói còn lại cần role Debater, Admin được bỏ qua. Sai role thì trả `code = "FORBIDDEN_PACKAGE_WORKSPACE"`, controller đổi thành **403**.
- Trừ 1 lượt nằm trong `StartDebateSessionAsync`, **chỉ với phòng 1v1 có AI, không phải trận giải**. Lượt được trừ trong cùng transaction với lệnh bắt đầu; nếu không đủ lượt thì rollback.

**Bằng chứng:**
- `Services/SystemService.BLL/Services/Payment/Implementations/PaymentService.cs`:
  - Dòng 176-177: `bool isOrganizer = string.Equals(package.PackageType, PackageConstants.PackageTypeOrganizer, ...); var roleCheckError = await EnsureUserHasPackageRoleAsync(userId, isOrganizer, cancellationToken);`
  - Dòng 76-119 (`EnsureUserHasPackageRoleAsync`): Admin được bỏ qua ở dòng 94-96; message "Chỉ tài khoản Người tổ chức…" và "Chỉ tài khoản Người tranh biện…" ở dòng 104-117 với mã `"FORBIDDEN_PACKAGE_WORKSPACE"`.
- `Services/SystemService/Controllers/Payment/PaymentsController.cs:16` (`api/payments`), `:36-37` (`POST package-purchase`), `:51-53`:
  ```csharp
  if (result.Code == "FORBIDDEN_PACKAGE_WORKSPACE") return StatusCode(StatusCodes.Status403Forbidden, result);
  ```
- Trừ lượt: `DS:2533-2535` (`isAiPractice = linkedMatch == null && IsOneVsOne(session) && session.Participants.Any(p => p.ParticipantType == ParticipantType.AI)`) và `DS:2563-2576`:
  ```csharp
  var consumeResult = await _entitlementService.ConsumeDebatePassAsync(userId, sessionId, cancellationToken);
  if (!consumeResult.Success) { await transaction.RollbackAsync(...); return ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, 0); }
  ```
  Hàm nằm trong `StartDebateSessionAsync` (`DS:2393`).
- Idempotent theo phiên: `EntitlementService.cs:189-211`. Phiên đã có usage `AI_DEBATE_PASS` thì trả `AlreadyConsumed = true`, không trừ thêm.

**Mâu thuẫn:** Report gọi tên `TargetRole`, nhưng code dùng `ServicePackages.PackageType` (`DEBATER`/`ORGANIZER`).

---

## 4. Schema hiện tại

**Kết luận:** DbContext có 43 entity. Tên bảng, PK và FK dưới đây lấy từ EF model, đúng với cấu hình trong `Services/SystemService.DAL/Configurations`.

| Bảng | PK | FK (cột → bảng) |
|---|---|---|
| AdminEntitlementGrants | GrantId | AdminUserId → Users; EntitlementId → UserPackageEntitlements; TargetUserId → Users |
| AiHintUsages | AiHintUsageId | — |
| AIJudgements | JudgementId | DebateSessionId → DebateSessions; WinnerParticipantId → DebateParticipants |
| Arguments | ArgumentId | ParticipantId → DebateParticipants; RoundId → DebateRounds |
| AuditLogs | AuditLogId | ActorUserId → Users |
| CompetitionDocuments | CompetitionDocumentId | CompetitionId → Competitions; UploadedBy → Users |
| CompetitionJudges | CompetitionJudgeId | CompetitionId → Competitions; UserId → Users |
| CompetitionMatchCheckIns | CheckInId | CompetitionMatchId → CompetitionMatches; UserId → Users |
| CompetitionMatches | CompetitionMatchId | AssignedJudgeUserId → Users; CompetitionId → Competitions; CompetitionRoundId → CompetitionRounds; DebateSessionId → DebateSessions; FinalizedByUserId → Users; NextMatchId → CompetitionMatches; WinnerTeamId → CompetitionTeams; WinnerUserId → Users |
| CompetitionRegistrations | RegistrationId | CompetitionId → Competitions; ReviewedBy → Users; UserId → Users |
| CompetitionRounds | CompetitionRoundId | CompetitionId → Competitions |
| Competitions | CompetitionId | CreatedBy → Users; FormatId → DebateFormats |
| CompetitionTeamMembers | TeamMemberId | TeamId → CompetitionTeams; UserId → Users |
| CompetitionTeamRequests | RequestId | CreatedByUserId → Users; RespondedByUserId → Users; TeamId → CompetitionTeams; UserId → Users |
| CompetitionTeams | TeamId | CaptainUserId → Users; CompetitionId → Competitions |
| CreditPackages | PackageId | — |
| CreditRules | RuleId | — |
| DebateChallenges | ChallengeId | ChallengedUserId → Users; ChallengerUserId → Users; DebateSessionId → DebateSessions; TopicId → Topics |
| DebateFormats | FormatId | — |
| DebateParticipants | ParticipantId | DebateSessionId → DebateSessions; UserId → Users |
| DebateRecordings | RecordingId | ArgumentId → Arguments; DebateSessionId → DebateSessions; UserId → Users |
| DebateRounds | RoundId | DebateSessionId → DebateSessions |
| **DebateScoreWeight** (entity `DebateCriteria`) | CriteriaId | — |
| DebateSessions | DebateSessionId | CreatedBy → Users; FormatId → DebateFormats; TopicId → Topics |
| JudgeScores | JudgeScoreId | CompetitionMatchId → CompetitionMatches; CriteriaId → DebateScoreWeight; DebateRoundId → DebateRounds; JudgeUserId → Users; MatchParticipantId → MatchParticipants |
| MatchParticipants | MatchParticipantId | CompetitionMatchId → CompetitionMatches; TeamId → CompetitionTeams; UserId → Users |
| MonitoringEvents | MonitoringEventId | — |
| Notifications | NotificationId | UserId → Users |
| PackageUsageTransactions | UsageId | EntitlementId → UserPackageEntitlements; UserId → Users |
| PaymentTransactions | PaymentId | PackageId → CreditPackages; ServicePackageId → ServicePackages; UserId → Users; WalletId → Wallets |
| RefreshTokens | Id | UserId → Users |
| RewardClaims | RewardClaimId | RuleId → CreditRules; UserId → Users |
| Roles | RoleId | — |
| SavedEvidence | SavedEvidenceId | UserId → Users |
| ServicePackages | PackageId | — |
| TermsAcceptances | TermsAcceptanceId | UserId → Users |
| Topics | TopicId | CompetitionId → Competitions; CreatedBy → Users |
| TournamentCertificates | Id | IssuedBy → Users; OrganizerId → Users; RevokedBy → Users; TournamentId → Competitions; UserId → Users |
| UserPackageEntitlements | EntitlementId | PackageId → ServicePackages; PaymentId → PaymentTransactions; UserId → Users |
| UserRoles | (UserId, RoleId) | RoleId → Roles; UserId → Users |
| Users | UserId | — |
| Wallets | WalletId | UserId → Users |
| WalletTransactions | WalletTransactionId | WalletId → Wallets |

**Bằng chứng:** `SystemDbContext.cs:17-64`, các dòng `DbSet<...>`.

**Bảng do SchemaBootstrap tạo khi khởi động**, theo `Services/SystemService.DAL/Context/SchemaBootstrap.cs`:

| Bảng | Dòng |
|---|---|
| Notifications | :19 |
| AuditLogs | :44 |
| MonitoringEvents | :64 |
| CompetitionDocuments | :111 |
| TermsAcceptances | :150 |
| TournamentCertificates | :200 |
| AiHintUsages | :250 |

Các phần còn lại là ALTER cột, ví dụ thời gian trận (MatchTiming) và ảnh giải (CompetitionImage).

**Script SQL mới nhất** (thư mục `Scripts/SQL`):
- `20261202_*`: AuditAndMonitoring, CompetitionReview, CompetitionTopics, Notifications, SavedEvidence, TermsAcceptances.
- `20261203_*`: AiHintUsages, MatchTiming, NormalizeRoles, TournamentCertificates, TurnPrepTiming, WelcomePassesAndRewardRules.
- `20261204_CompetitionImage.sql`.
- Không có file `ADPP_Setup.sql`. Tìm `ADPP_Setup*.sql` trong repo: 0 file. Script tạo DB gốc là `Scripts/SQL/AIDebate-V0.9.sql`.

**Bảng có trong `AIDebate-V0.9.sql` nhưng KHÔNG có trong DbContext** (code không dùng):

| Bảng | Dòng |
|---|---|
| ArgumentScores | :459 |
| AIFeatures | :490 |
| AIModelConfigs | :517 |
| AIHints | :553 |
| AIUsageLogs | :590 |
| SubscriptionPlans | :846 |
| PlanBenefits | :875 |
| UserSubscriptions | :909 |
| UserStatistics | :957 |
| SkillStatistics | :996 |
| Achievements | :1034 |
| UserAchievements | :1058 |
| Reports | :1084 |

**Trả lời các câu cụ thể:**
- **DebateParticipants:** vẫn còn (`SystemDbContext.cs:44`).
- **Arguments:** có FK tới **Participant**, không tới User trực tiếp. Cụ thể là `ParticipantId → DebateParticipants` và `RoundId → DebateRounds`.
- **Certificate:** có, bảng `TournamentCertificates` (`SystemDbContext.cs:56`). Cột giải tên là `TournamentId → Competitions`.
- **Evidence bank:** phía SystemService chỉ có `SavedEvidence`, là dẫn chứng người học đã lưu (`SystemDbContext.cs:60`, `Scripts/SQL/20261202_SavedEvidence.sql:2`). Kho fact nằm ở evaluator, bảng Postgres `fact_card` (`AiServices/ai-evaluator-service/app/rag/store.py:18, 97`).
- **Terms acceptance:** có, `TermsAcceptances` (`SystemDbContext.cs:64`).
- **Competition topic:** **không có bảng riêng**. Bảng `Topics` có cột `CompetitionId → Competitions`; NULL là đề chung.
- **Competition review document:** có, `CompetitionDocuments` (`SystemDbContext.cs:55`).
- **Recordings:** có, `DebateRecordings` (`SystemDbContext.cs:46`).

**Ghi chú:** Bảng tiêu chí chấm tên là **`DebateScoreWeight`** trong EF config, khác tên DbSet `DebateCriteria`. Script `AIDebate-V0.9.sql:178` lại tạo bảng tên `DebateCriteria`. Khi viết report cần dùng tên bảng thật trên DB.

---

## 5. Trạng thái của các entity

Hầu hết trạng thái lưu dạng **string**, không có enum và không có CHECK constraint trong EF. Ngoại lệ:
- `SessionStatus` là enum.
- `CompetitionTeamRequests.Status` có CHECK trong SQL.

Dưới đây là các giá trị code thực sự gán hoặc so sánh.

| Entity | Giá trị | Bằng chứng |
|---|---|---|
| DebateSession.Status | enum `SessionStatus`: `Waiting=1`, `InProgress=2`, `Completed=3`, `Cancelled=4` | `Services/SystemService.DAL/Entities/Debate/Enums/SessionStatus.cs:3-9` |
| Competition.Status | `Draft` (mặc định), `OpenRegistration`, `RegistrationClosed`, `Ongoing`, `Completed`, `Cancelled` | `Competition.cs:25` (`= "Draft"`); chuyển trạng thái: `CompetitionService.cs:770, 782, 788, 822, 826`; `CTS:1349` (`Completed` sau chung kết) |
| Competition.ApprovalStatus | `NotSubmitted`, `Pending`, `Approved`, `Rejected` | `Services/SystemService.DAL/Entities/Competition/CompetitionApprovalStatuses.cs:10-15` |
| CompetitionMatch.Status | `Scheduled` (mặc định), `Ready`, `Ongoing`, `Evaluating`, `Completed`, `Bye` | `CompetitionMatch.cs:27`; `Ready`: `CTS:1336`; `Ongoing`: `Services/SystemService.DAL/Repositories/Debate/Implementations/DebateRepository.cs:392`; `Evaluating`: `DebateRepository.cs:304`; `Completed`: `CTS:1319`; `Bye`: `CTS:175` |
| CompetitionMatch.EvaluationStatus | `Pending` (mặc định), `Completed`, `Failed`, `TimedOut` | `CompetitionMatch.cs:28`; `DS:3097` (`"Completed"`); `DS:3142` (`TimedOut`/`Failed`); `CompetitionDebateBridgeService.cs:135` (`Pending`) |
| CompetitionMatch.DecisionType | `ACCEPT`, `OVERRIDE`, `MANUAL_FINALIZE`, `FORFEIT` | `CTS:1106-1110`, `CTS:399` |
| CompetitionRound.Status | `Pending` (mặc định), `Ongoing`, `Completed` | `CompetitionRound.cs:15`; `CTS:1357, 1364` |
| CompetitionRegistration.Status | `Pending` (mặc định), `Approved`, `Rejected`, `Cancelled` | `CompetitionRegistration.cs:11`; `CompetitionRegistrationService.cs:160` (`Approved`), `:198` (`Rejected`); `CompetitionOrganizerService.cs:668` (`Cancelled`) |
| CompetitionTeam.Status | `Forming`, `Pending`, `Active`, `Rejected`, `Withdrawn`, `Removed` | `CompetitionTeamStatuses.cs:11-16` |
| CompetitionTeamRequest.Status | `Pending`, `Accepted`, `Rejected`, `Cancelled`; RequestType: `Invitation`, `JoinRequest` | `CompetitionTeamRequest.cs:13`; CHECK ở `Scripts/SQL/AIDebate-V0.9.sql:1380-1392` |
| PaymentTransaction.Status | `Pending` (mặc định), `Paid`, `Failed`, `Cancelled`, `Expired` | `PaymentTransaction.cs:24`; `PaymentService.cs:528` (`Failed`), `:574` (`Paid`), `:737` (`Cancelled`), `:771` (`Expired`) |
| PackageUsageTransaction.Status | `CONSUMED`, `REFUNDED` | `PackageUsageTransaction.cs:14` |
| TournamentCertificate.Status | lớp `CertificateStatuses` | `Services/SystemService.DAL/Entities/Competition/TournamentCertificate.cs:6` |
| FactCard.status (Python) | mặc định `"approved"`; tìm kiếm chỉ lấy `status = 'approved'`. Phía SystemService chấp nhận `pending`, `approved`, `rejected` khi gọi API kho kiến thức | `AiServices/ai-evaluator-service/app/rag/schemas.py:17`; `app/rag/store.py:18, 59`; `Services/SystemService.BLL/Services/KnowledgeBase/Implementations/KnowledgeBaseService.cs:23-28` |

**Ghi chú:** Không có trận ở trạng thái "Draw" hay "Tie". Chuỗi `"TIE"` chỉ xuất hiện trong gợi ý người thắng của AI (`DS:3028, 3340`) và trong audit OVERRIDE (`CTS:1264`).

---

## 6. Linh tinh

### 6a. Model mặc định của AI Evaluator
**Kết luận:**
- **Mặc định trong code** là provider `groq` với model **`llama-3.3-70b-versatile`**.
- **Bản deploy trên Azure** ghi đè bằng biến môi trường `GROQ_MODEL = openai/gpt-oss-120b`.
- README đúng về giá trị mặc định trong code; report đúng về bản đang chạy.

**Bằng chứng:**
- `AiServices/ai-evaluator-service/app/config.py:21`: `llm_provider: str = "groq"`
- `app/config.py:42`: `groq_model: str = "llama-3.3-70b-versatile"`
- `app/config.py:43-45`: `groq_reasoning_effort` (dùng cho model reasoning như `openai/gpt-oss-120b`).
- Azure: `az containerapp show -n adpp-ai-evaluator -g rg-adpp-dev`, biến `GROQ_MODEL` = `openai/gpt-oss-120b`. Chỉ đọc tên và giá trị biến này.

### 6b. Mật khẩu admin2 trên repo public
**Kết luận (chỉ báo, không sửa):**
- `Scripts/SQL/SeedAdmin2.sql` **còn mật khẩu dạng chữ rõ** ở comment dòng 1. Báo cáo này không chép lại giá trị.
- `DevAccountSeeder.cs` **không còn mật khẩu chữ rõ**, chỉ có BCrypt hash.

**Bằng chứng:**
- `Scripts/SQL/SeedAdmin2.sql:1`: dạng `-- Test admin account …: admin2@test.com / <mật khẩu> (development database only).`
- `Services/SystemService/Services/DevAccountSeeder.cs:21`: `private const string PasswordHash = "<BCrypt $2…, 60 ký tự>";`
  - Tìm mẫu `@test.com / …` hoặc `password is/: …` trong file: 0 kết quả.
  - Commit gần nhất đụng file là `230497a`.

**Mâu thuẫn:** HANDOVER 4.2 nói mật khẩu nằm trong comment của **cả hai** file; hiện chỉ còn ở `SeedAdmin2.sql`. Lịch sử git vẫn giữ mọi bản cũ.

---

## Mâu thuẫn phát hiện

| Hạng mục | Code nói gì | Test / HANDOVER / quy định nói gì |
|---|---|---|
| Ngưỡng hòa | Chỉ hòa khi `proScore == conScore` (`CTS:1215`); chênh 0.01 vẫn có người thắng | `participant.md:25`: chênh ≤ 0.5 là hòa; HANDOVER 4.2 cũng ghi "chênh ≤ 0.5" |
| Xử lý hòa | Trả 400 `BAD_REQUEST`, bắt OVERRIDE (`CTS:1217`); không lưu Draw | `participant.md:25-26`: tính hòa, vòng loại trực tiếp dùng tie-break Liên quan rồi BTC quyết |
| Tie-break Relevance | Không có (0 kết quả `Relevance` trong BLL) | `participant.md:26` có quy định |
| Test hòa | FIN-11 expect 400 + "tie" (khớp code) | Không test nào cho luật ≤ 0.5 hay tie-break; unit test không có case hòa |
| `WinnerMatchParticipantId` | Có trong DTO, service không dùng | Client có thể nghĩ chọn được người thắng trực tiếp |
| Luồng sẵn sàng/công bố đề | Đã commit (`16f2380`) | HANDOVER 4.1: "chưa commit" |
| Event sẵn sàng | `CompetitionMatchCheckIn`, `CompetitionMatchBothReady` | HANDOVER 4.1: `MatchReadyChanged` |
| Khóa thời gian | Trận khóa sau khi công bố đề; thời gian cấp giải vẫn sửa được khi giải `Ongoing` | Câu hỏi "khóa sau khi giải bắt đầu": chỉ đúng ở cấp trận |
| Role mua gói | Suy ra từ `ServicePackages.PackageType`; không có `TargetRole` | Report dùng tên `TargetRole` |
| Bảng payment cũ | `Wallets`, `WalletTransactions`, `CreditPackages`, `CreditRules`, `RewardClaims` vẫn trong DbContext; `PaymentTransactions` FK sang cả `CreditPackages` lẫn `ServicePackages` | Refactor "packages & entitlements" có thể bị hiểu là đã bỏ hệ ví/credit |
| Subscription | `SubscriptionPlans`, `PlanBenefits`, `UserSubscriptions` không có trong DbContext | Vẫn còn trong `AIDebate-V0.9.sql` (cùng 10 bảng không dùng khác) |
| Tên bảng tiêu chí | EF map `DebateCriteria` vào bảng `DebateScoreWeight` | `AIDebate-V0.9.sql:178` tạo bảng `DebateCriteria` |
| Model evaluator | Mặc định code `llama-3.3-70b-versatile` | Report ghi `openai/gpt-oss-120b`: đúng với env Azure, không phải mặc định |
| Mật khẩu admin2 | Còn chữ rõ ở `SeedAdmin2.sql:1`; `DevAccountSeeder.cs` chỉ còn hash | HANDOVER 4.2: nằm trong comment cả hai file |
