# Prompt FE: Trang "Quản lý cuộc thi" của admin (chỉ xem, khóa, ẩn, xét duyệt)

Apply Apple design skill.

## Vì sao phải làm lại

Trang `/admin/competitions` (`pages/admin/CompetitionManagement/CompetitionManagement.tsx`) đang dùng `CompetitionManagementView` và `CompetitionAdminDetailModal`. Hai component này gọi các API **chỉ dành cho người tạo giải**: tạo, sửa, mở/đóng đăng ký, bắt đầu, kết thúc, hủy, xóa. Vì vậy admin bị BE trả 403.

`adminApi.blockCompetition` cũng đang gọi `POST /competitions/{id}/cancel`. Endpoint này chỉ người tạo giải gọi được, và hủy giải là việc khác với khóa giải.

Theo policy, **admin không được chỉnh sửa giải**: nội dung giải do ban tổ chức tự chịu trách nhiệm. Admin chỉ được:
1. **Xem** mọi giải và chi tiết từng giải.
2. **Khóa giải** (và mở khóa).
3. **Ẩn giải khỏi trang chính** (và hiện lại).
4. **Xét duyệt** giải (duyệt hoặc từ chối). Phần này đã có ở `/admin/competition-reviews`.

`CompetitionManagementView` vẫn được trang organizer `pages/organizer/CompetitionManagement` dùng, nên **giữ nguyên, không sửa** component này. Trang admin chuyển sang component mới chỉ gọi API admin.

## API (đều cần JWT của tài khoản Admin; trả `ApiResponse<T>` = `{ success, message, data }`)

| Method | Path | Ghi chú |
|---|---|---|
| GET | `/api/admin/competitions` | Query: `keyword`, `status`, `approvalStatus`, `competitionType` (`INDIVIDUAL`/`TEAM`), `visibility` (`all` mặc định / `visible` / `hidden` / `blocked`), `page`, `pageSize` (tối đa 50) |
| GET | `/api/admin/competitions/{id}` | Chi tiết chỉ để xem (bên dưới) |
| POST | `/api/admin/competitions/{id}/block` | body `{ reason: string }`, **bắt buộc**, tối đa 1000 ký tự, ban tổ chức sẽ thấy |
| POST | `/api/admin/competitions/{id}/unblock` | không có body |
| POST | `/api/admin/competitions/{id}/hide` | body `{ reason?: string }`, tối đa 500 ký tự |
| POST | `/api/admin/competitions/{id}/unhide` | không có body |
| POST | `/api/admin/competition-reviews/{id}/approve` · `/reject` | Đã có. Reject bắt buộc `note` |
| GET | `/api/competitions/{id}/documents/{documentId}/content` | Tải giấy tờ (blob) |

**Không có** API sửa giải cho admin. Đừng hiện form sửa, nút xóa hay các nút đổi trạng thái giải trên trang admin.

Danh sách trả:
```ts
{
  items: {
    competitionId: number; title: string; competitionType: "INDIVIDUAL" | "TEAM";
    status: string;                    // Draft, OpenRegistration, RegistrationClosed, Ongoing, Completed, Cancelled
    approvalStatus: "NotSubmitted" | "Pending" | "Approved" | "Rejected";
    expectedReviewBy: string | null;
    isPublic: boolean; isHidden: boolean; isBlocked: boolean;
    organizerId: number; organizerName: string; organizerEmail: string | null;
    registrationStart: string; registrationEnd: string; startDate: string; createdAt: string;
    participants: number; maxParticipants: number | null;
  }[];
  totalCount: number; page: number; pageSize: number;
  hiddenCount: number; blockedCount: number; pendingReviewCount: number;
}
```

Chi tiết trả:
```ts
{
  // 3 phần giống hệt GET /api/admin/competition-reviews/{id}
  competition: AdminCompetitionInfo;           // { competitionId, title, description, competitionType, status, approvalStatus, formatName, maxParticipants, registrationStart, registrationEnd, startDate, endDate, isPublic, allowSpectators, forfeitAfterMinutes, createdAt, ... }
  organizer: { userId: number; fullName: string; email: string | null; phoneNumber: string | null; userCode: string | null };
  review: CompetitionReviewResponse;           // trạng thái duyệt + giấy tờ
  moderation: {
    isHidden: boolean; hiddenAt: string | null; hiddenByName: string | null; hiddenReason: string | null;
    isBlocked: boolean; blockedAt: string | null; blockedByName: string | null; blockReason: string | null;
  };
  registrations: { userId: number; fullName: string; email: string | null; status: string; registeredAt: string }[];
  teams: { teamId: number; teamName: string; status: string; captainName: string; memberNames: string[] }[];
  judges: { userId: number; fullName: string; email: string | null }[];
  roundCount: number;
  matchesByStatus: Record<string, number>;     // ví dụ { "Completed": 3, "Ongoing": 1 }
}
```
Các action block/unblock/hide/unhide trả `moderation` mới, dùng để cập nhật UI ngay. Lỗi: 400 (thiếu lý do), 404, 409 (đã khóa / chưa khóa / đã ẩn…). Hiện `message` của BE.

## Ý nghĩa với người dùng (để viết nhãn và hộp xác nhận)

- **Ẩn khỏi trang chính:** giải biến khỏi danh sách giải công khai. Ban tổ chức vẫn quản lý bình thường, người đã tham gia vẫn vào được bằng link.
- **Khóa giải:** giải bị ẩn và **đóng băng**. Ban tổ chức không đổi trạng thái, không sửa, không tạo bracket, không gán giám khảo, không chốt kết quả được. Người chơi không đăng ký hay đổi đội được, trận không bắt đầu được. Ban tổ chức vẫn được hủy giải. Mở khóa thì mọi thứ trở lại như cũ.

## Cần làm

### 1. API client (`api/adminApi.ts`)
- Thêm `getCompetitions(params)`, `getCompetition(id)`, `blockCompetition(id, reason)`, `unblockCompetition(id)`, `hideCompetition(id, reason?)`, `unhideCompetition(id)` theo bảng trên.
- **Sửa `blockCompetition`**: bỏ gọi `/competitions/{id}/cancel`, chuyển sang `/admin/competitions/{id}/block` với `reason`. Cập nhật chỗ đang dùng ở `AdminCompetitionReviewDetail.tsx` (nút khóa phải mở modal nhập lý do) và `test/CompetitionReview.test.tsx`.
- Thêm type vào `types/` (ví dụ `adminCompetition.types.ts`).

### 2. Trang danh sách `pages/admin/CompetitionManagement/CompetitionManagement.tsx` (viết lại, không dùng `CompetitionManagementView`)
- **Header:** tiêu đề "Quản lý cuộc thi", 3 thẻ số liệu nhỏ: Chờ duyệt (`pendingReviewCount`, bấm vào sang `/admin/competition-reviews`), Đang ẩn (`hiddenCount`), Đang khóa (`blockedCount`). Bấm thẻ ẩn/khóa thì lọc theo `visibility`.
- **Bộ lọc:** ô tìm (tên giải, tên/email ban tổ chức; debounce 300 ms), chọn trạng thái giải, trạng thái duyệt, thể thức, hiển thị (Tất cả / Đang hiện / Đang ẩn / Đang khóa). Lưu bộ lọc vào query string.
- **Bảng:** Giải (tên + thể thức), Ban tổ chức (tên, email), Trạng thái giải (dùng `CompetitionStatusBadge`), Duyệt (badge theo `approvalStatus`; `Pending` kèm "hạn {expectedReviewBy}"), Hiển thị (badge "Đang khóa" đỏ / "Đã ẩn" xám / "Công khai"), Người tham gia (`participants`/`maxParticipants`), Ngày bắt đầu, và cột hành động.
- **Cột hành động** chỉ gồm các nút sau, không có nút nào khác:
  - "Xem": mở trang chi tiết.
  - "Duyệt": chỉ khi `approvalStatus === "Pending"`, dẫn sang `/admin/competition-reviews/{id}`.
  - Menu "…":
    - "Ẩn khỏi trang chính" hoặc "Hiện lại", tùy `isHidden`.
    - "Khóa giải" hoặc "Mở khóa", tùy `isBlocked`.
- Phân trang theo `totalCount`. Có trạng thái loading, rỗng và lỗi (kèm nút thử lại).

### 3. Trang chi tiết mới `pages/admin/CompetitionManagement/AdminCompetitionDetail.tsx`, route `competitions/:id` trong `routes/AdminRoutes.tsx`
- **Chỉ đọc.** Không có input sửa thông tin giải.
- **Banner trên cùng:**
  - Giải đang khóa: banner đỏ "Giải đang bị khóa", kèm lý do, người khóa, thời điểm, và nút "Mở khóa".
  - Giải đang ẩn: banner xám, kèm lý do nếu có, và nút "Hiện lại".
- **Khối thông tin giải:** tên, mô tả, thể thức, số người tối đa, các mốc thời gian, công khai, khán giả, luật bỏ cuộc, ngày tạo.
- **Khối ban tổ chức:** tên, email, điện thoại.
- **Khối duyệt:** dùng lại `ReviewStatusCard` và danh sách giấy tờ đã có ở trang duyệt giải (xem/tải bằng blob). Nếu `Pending` thì có nút "Đi tới xét duyệt".
- **Tabs:** "Người đăng ký" (INDIVIDUAL) hoặc "Đội" (TEAM, kèm đội trưởng và thành viên), "Giám khảo", "Trận đấu" (số vòng `roundCount` + số trận theo từng trạng thái `matchesByStatus`).
- **Thanh hành động** (sticky): Ẩn/Hiện lại, Khóa/Mở khóa.

### 4. Hộp xác nhận
- **Khóa giải:** modal có textarea **bắt buộc** "Lý do khóa (ban tổ chức sẽ thấy)", đếm ký tự /1000, nút xác nhận màu đỏ, disabled khi rỗng. Ghi rõ hậu quả: "Giải sẽ bị ẩn và đóng băng: ban tổ chức không thao tác được, người chơi không đăng ký hay thi đấu được cho đến khi mở khóa."
- **Ẩn giải:** modal có textarea **không bắt buộc** "Lý do (ban tổ chức sẽ thấy)", tối đa 500 ký tự. Ghi rõ: "Giải chỉ biến khỏi trang chính; ban tổ chức và người đã tham gia vẫn dùng bình thường."
- **Mở khóa / Hiện lại:** hộp xác nhận ngắn.
- Thành công thì toast, cập nhật dòng hoặc banner từ `moderation` trả về. Lỗi 409 thì hiện `message` và tải lại.

### 5. Phía organizer và người học (dữ liệu đã có trong `GET /api/competitions/{id}`)
- Chi tiết giải trả thêm `isHidden`, `isBlocked`, `blockReason`. `blockReason` chỉ có giá trị với chủ giải, giám khảo và admin; người khác nhận `null`.
- **Organizer** (`OrganizerCompetitionDetail`, `OverviewTab`): nếu `isBlocked` thì hiện banner đỏ "Giải đang bị quản trị viên tạm khóa" kèm `blockReason`, và disable mọi nút thao tác trừ "Hủy giải". Nếu `isHidden` thì hiện banner xám "Giải đang bị ẩn khỏi trang chính".
- **Người học** (`CompetitionDetailPage`): nếu `isBlocked` thì hiện banner "Giải đang tạm khóa", ẩn nút đăng ký, tạo đội và check-in.
- Danh sách giải công khai: BE đã tự bỏ giải bị ẩn hoặc khóa, FE không cần lọc.

### 6. Thông báo mới (thêm icon trong `NotificationIcon` / toaster / chuông), gửi cho ban tổ chức, link `/organizer/competitions/{id}`
`COMPETITION_BLOCKED`, `COMPETITION_UNBLOCKED`, `COMPETITION_HIDDEN`, `COMPETITION_UNHIDDEN`. Khi nhận được mà đang xem đúng giải thì tải lại chi tiết giải.

## Test (vitest)
- Trang admin không render nút Sửa, Xóa, Mở đăng ký, Bắt đầu, Kết thúc, Hủy, và không gọi các hàm tương ứng của `competitionApi`.
- Khóa giải: nút xác nhận disabled khi lý do rỗng; gọi `adminApi.blockCompetition(id, reason)` (không còn gọi `/cancel`); thành công thì badge đổi sang "Đang khóa".
- Ẩn giải: gọi `hideCompetition` khi không nhập lý do; badge đổi sang "Đã ẩn".
- Bộ lọc `visibility=blocked` gọi API đúng query.
- Organizer: `isBlocked` thì nút "Mở đăng ký" disabled và banner hiện lý do.
