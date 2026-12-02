# Prompt FE: Duyệt giải đấu (organizer gửi giấy tờ, admin duyệt)

Apply Apple design skill.

BE đã có luồng duyệt giải. Từ nay giải mới tạo phải được admin duyệt thì mới **mở đăng ký** được. Organizer tải giấy tờ lên, gửi duyệt, rồi xem hạn duyệt dự kiến. Admin có hàng chờ để duyệt hoặc từ chối. Mọi API trả `ApiResponse<T>` = `{ success, message, data }` và cần JWT. Lỗi trả 400/403/404/409, hiện `message` cho người dùng (BE đã viết tiếng Việt).

## Trạng thái duyệt (`approvalStatus`)

| Giá trị | Nhãn | Ý nghĩa |
|---|---|---|
| `NotSubmitted` | Chưa gửi duyệt | Mới tạo, đang chuẩn bị giấy tờ |
| `Pending` | Đang chờ duyệt | Đã gửi; giải và giấy tờ bị khóa |
| `Approved` | Đã duyệt | Được mở đăng ký; giải hiện trên danh sách công khai |
| `Rejected` | Bị từ chối | Có lý do; sửa rồi gửi lại |

`approvalStatus` và `expectedReviewBy` (ISO UTC, có thể null) có trong:
- `GET /api/competitions/{id}` (chi tiết giải)
- Response tạo/sửa giải
- Danh sách giải của organizer (`ManagedCompetitionDto` ở trang `OrganizerCompetitions`)

Giải cũ đều là `Approved`. Danh sách giải công khai (`GET /api/competitions`) giờ chỉ trả giải đã duyệt.

**Giải chưa duyệt:** `GET /api/competitions/{id}` trả **404** cho người ngoài; chỉ chủ giải, giám khảo của giải và admin xem được. Endpoint này không bắt buộc đăng nhập, nhưng BE đọc JWT nếu có để biết ai đang xem, nên request từ trang organizer phải **gửi kèm token** (axios instance hiện tại đã làm vậy). Trang chi tiết giải phía người học gặp 404 thì hiện trạng thái "Không tìm thấy giải" sẵn có, không coi là lỗi hệ thống.

## API phía organizer

| Method | Path | Ghi chú |
|---|---|---|
| GET | `/api/competitions/{id}/review` | `CompetitionReviewResponse` (bên dưới) |
| POST | `/api/competitions/{id}/documents` | multipart: `file`, `documentType`, `note?` → `CompetitionDocumentDto` |
| DELETE | `/api/competitions/{id}/documents/{documentId}` | |
| GET | `/api/competitions/{id}/documents/{documentId}/content` | File (cần JWT: tải bằng axios `responseType: "blob"`, không dùng `<a href>` trơn) |
| POST | `/api/competitions/{id}/submit-review` | body `{ note?: string }` (≤1000 ký tự) |
| POST | `/api/competitions/{id}/withdraw-review` | Rút lại khi đang `Pending` |

`CompetitionReviewResponse`:
```ts
{
  competitionId: number;
  approvalStatus: "NotSubmitted" | "Pending" | "Approved" | "Rejected";
  submittedAt: string | null;
  expectedReviewBy: string | null;     // hạn duyệt dự kiến
  isOverdue: boolean;                  // đang chờ mà đã quá hạn
  mayDelayRegistration: boolean;       // hạn duyệt sau ngày mở đăng ký dự kiến
  expectedWorkingDays: number;         // hiện là 3
  requestNote: string | null;          // lời nhắn organizer gửi admin
  reviewedAt: string | null;
  reviewedByName: string | null;
  reviewNote: string | null;           // ghi chú khi duyệt / lý do từ chối
  canEdit: boolean;                    // được thêm/xóa giấy tờ
  canSubmit: boolean;                  // được bấm gửi duyệt
  missingDocumentTypes: string[];      // mã loại giấy tờ bắt buộc còn thiếu
  documents: CompetitionDocumentDto[];
  documentTypes: { code: string; label: string; required: boolean }[];
  maxDocumentBytes: number;            // 10 MB
  maxDocuments: number;                // 10
}
```
`CompetitionDocumentDto`: `{ documentId, documentType, documentTypeLabel, fileName, contentType, sizeBytes, note, uploadedAt, downloadUrl }`. `downloadUrl` là path API, gọi qua axios.

File nhận được: PDF, DOC, DOCX, PNG, JPG. Kiểm tra loại file và dung lượng ở FE trước khi gửi (`accept=".pdf,.doc,.docx,.png,.jpg,.jpeg"`), nhưng vẫn hiện lỗi BE nếu có. BE còn kiểm tra **nội dung thật** của file (ví dụ file đổi đuôi thành .pdf sẽ bị từ chối với "Nội dung file không đúng định dạng đã khai báo."), nên luôn hiện `message` lỗi ngay tại dòng file đó. Gửi `file` với đúng `Content-Type` của trình duyệt (`File.type`), không tự đặt. Danh sách loại giấy tờ **lấy từ `documentTypes`, không hard-code**: sau này BE sẽ thêm loại và đánh dấu bắt buộc.

## Phía organizer: cần làm

### 1. Sau khi tạo giải (`components/competition/management/CompetitionFormModal.tsx`)
Tạo xong thì điều hướng tới `/organizer/competitions/{id}/review`. Nếu đang hiện toast thành công, đổi nội dung thành: "Đã tạo giải. Tải giấy tờ và gửi duyệt để mở đăng ký."

### 2. Tab mới "Duyệt giải" trong `OrganizerCompetitionDetail`
- Thêm `{ id: "review", label: "Duyệt giải" }` vào `COMPETITION_TABS` (`pages/organizer/shared/organizerNav.ts`). Tab chỉ hiện cho **owner**, giống tab registrations.
- Tạo `pages/organizer/Competitions/tabs/ReviewTab.tsx`, gồm:
  - **Thẻ trạng thái** ở đầu tab: nhãn và màu theo `approvalStatus`.
    - `Pending`: "Đã gửi lúc …, dự kiến có kết quả trước **{expectedReviewBy}** ({expectedWorkingDays} ngày làm việc)". Luôn hiển thị `expectedReviewBy` do BE trả về, **không tự tính ở FE** (BE đã trừ cuối tuần và ngày lễ).
      - `isOverdue`: thêm dòng "Đã quá hạn dự kiến, admin sẽ xử lý sớm".
      - `mayDelayRegistration`: cảnh báo vàng "Hạn duyệt dự kiến sau ngày mở đăng ký bạn đặt, đăng ký có thể mở muộn hơn".
    - `Rejected`: khung đỏ hiện `reviewNote` là "Lý do", kèm `reviewedAt`.
    - `Approved`: hiện `reviewNote` nếu có, kèm nút "Mở đăng ký" (dùng lại action `open` của `OverviewTab`).
  - **Danh sách giấy tờ**: mỗi dòng có icon theo loại file, `fileName`, `documentTypeLabel`, dung lượng, `uploadedAt`, `note`, nút Tải về và nút Xóa (Xóa chỉ hiện khi `canEdit`).
  - **Vùng tải lên** (chỉ khi `canEdit`): kéo thả hoặc chọn file, chọn loại giấy tờ (select từ `documentTypes`, loại bắt buộc có dấu `*`), ghi chú tùy chọn, thanh tiến trình. Đủ `maxDocuments` thì khóa vùng tải lên và hiện "Tối đa {maxDocuments} giấy tờ".
  - **Thiếu giấy tờ bắt buộc** (`missingDocumentTypes` khác rỗng): liệt kê nhãn các loại còn thiếu.
  - **Gửi duyệt**: textarea "Lời nhắn cho admin (không bắt buộc)" và nút "Gửi duyệt" (disabled khi `!canSubmit`).
    - Trước khi gửi, mở hộp xác nhận: "Sau khi gửi, giải và giấy tờ sẽ bị khóa đến khi admin xử lý. Thời gian duyệt dự kiến {expectedWorkingDays} ngày làm việc."
    - Khi `Rejected`, nút đổi thành "Gửi lại".
  - **Rút lại** (khi `Pending`): nút phụ "Rút lại yêu cầu", có xác nhận.
- Lắng nghe `useNotificationCreated`: nếu nhận `COMPETITION_APPROVED` hoặc `COMPETITION_REVIEW_REJECTED` có `data.competitionId` trùng giải đang xem thì tải lại review và chi tiết giải.

### 3. Chỗ khác của organizer
- **`OverviewTab`**:
  - Khi `approvalStatus !== "Approved"`: ẩn hoặc disable nút "Mở đăng ký" và hiện banner dẫn sang tab "Duyệt giải": "Giải cần được duyệt trước khi mở đăng ký".
  - Khi `Pending`: disable nút sửa giải. BE trả 409 nếu vẫn sửa.
- **`OrganizerCompetitions`** (danh sách): thêm badge trạng thái duyệt cạnh badge `status`. `Pending` hiện kèm "dự kiến {ngày}".

## Phía admin

### API
| Method | Path | Ghi chú |
|---|---|---|
| GET | `/api/admin/competition-reviews?status=Pending&keyword=&page=1&pageSize=20` | `status`: Pending (mặc định), Approved, Rejected, NotSubmitted, All |
| GET | `/api/admin/competition-reviews/{id}` | `{ competition: { competitionId, title, description, competitionType, status, approvalStatus, formatId, formatName, maxParticipants, registrationStart, registrationEnd, startDate, endDate, startedAt, completedAt, isPublic, allowSpectators, forfeitAfterMinutes, createdAt, updatedAt }, organizer: { userId, fullName, email, phoneNumber, userCode }, review: CompetitionReviewResponse }` |
| POST | `/api/admin/competition-reviews/{id}/approve` | body `{ note?: string }` |
| POST | `/api/admin/competition-reviews/{id}/reject` | body `{ note: string }` (**bắt buộc**, là lý do) |
| GET | `/api/competitions/{id}/documents/{documentId}/content` | Admin tải được giấy tờ |

Danh sách trả `{ items, totalCount, page, pageSize, pendingCount, overdueCount }`. Mỗi item gồm `competitionId, title, competitionType, status, approvalStatus, organizerId, organizerName, organizerEmail, submittedAt, expectedReviewBy, isOverdue, registrationStart, startDate, documentCount, reviewedAt`. Với `Pending`, BE đã sắp xếp hạn sớm nhất lên trước.

### Trang cần làm
- **Route**: thêm vào `routes/AdminRoutes.tsx`:
  - `competition-reviews` → `AdminCompetitionReviews`
  - `competition-reviews/:id` → `AdminCompetitionReviewDetail`

  Thông báo `COMPETITION_REVIEW_SUBMITTED` đã trỏ tới `/admin/competition-reviews/{id}`.
- **Sidebar** (`components/layout/Sidebar.tsx`): thêm mục "Duyệt giải đấu" cạnh "Quản lý cuộc thi", kèm badge `pendingCount` (đỏ nếu `overdueCount > 0`).
- **Trang danh sách**:
  - Tabs Chờ duyệt / Đã duyệt / Từ chối / Tất cả, ô tìm theo tên giải, tên hoặc email organizer, phân trang.
  - Cột: Giải, Organizer, Gửi lúc, **Hạn dự kiến** (đỏ và nhãn "Quá hạn" nếu `isOverdue`; còn dưới 24 giờ thì vàng), Ngày mở đăng ký, Số giấy tờ.
  - Bấm một dòng để mở trang chi tiết.
- **Trang chi tiết**:
  - Hai cột: trái là thông tin giải (tên, mô tả, loại, thể thức, số người tối đa, các mốc thời gian, công khai, khán giả, luật bỏ cuộc) và organizer (tên, email, điện thoại). Phải là thẻ trạng thái duyệt, `requestNote`, danh sách giấy tờ (xem hoặc tải; PDF và ảnh mở preview trong modal từ blob).
  - Thanh hành động cố định ở dưới (chỉ khi `Pending`):
    - "Duyệt": modal có ghi chú tùy chọn.
    - "Từ chối": modal bắt buộc nhập lý do, nút disabled khi rỗng.
  - Thành công thì toast, tải lại, rồi quay về danh sách.
  - BE trả 409 (ví dụ organizer vừa rút lại hoặc admin khác đã xử lý): hiện `message` và tải lại.

## Thông báo mới (thêm icon vào `NotificationToaster`/`NotificationBell`)
- `COMPETITION_REVIEW_SUBMITTED` (admin) → `/admin/competition-reviews/{id}`
- `COMPETITION_APPROVED` (organizer) → `/organizer/competitions/{id}/review`
- `COMPETITION_REVIEW_REJECTED` (organizer) → `/organizer/competitions/{id}/review`

Hiển thị giờ theo giờ Việt Nam, dùng helper format ngày giờ sẵn có (`formatLocalDateTime`).

## Test (vitest)
- `ReviewTab`:
  - `canEdit=false` thì không có vùng tải lên và không có nút xóa.
  - `canSubmit=false` thì nút Gửi duyệt disabled.
  - `Pending` hiện hạn dự kiến; `mayDelayRegistration` hiện cảnh báo.
  - `Rejected` hiện lý do và nút "Gửi lại".
- Upload: file .exe hoặc lớn hơn `maxDocumentBytes` bị chặn ở FE, không gọi API.
- Admin detail: nút Từ chối disabled khi lý do rỗng; gọi đúng endpoint approve/reject.
- `OverviewTab`: giải `NotSubmitted` không bấm được "Mở đăng ký".
