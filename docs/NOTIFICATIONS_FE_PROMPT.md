# Prompt FE: Thông báo realtime (toast góc phải + chuông)

Apply Apple design skill.

Làm thông báo cho `frontend-adpp`. BE đã xong: mỗi thông báo mới được lưu lại và đẩy realtime qua hub SignalR đang dùng.

## Mục tiêu người dùng thấy

1. Có thông báo mới (ví dụ ai đó mời mình vào đội 2v2): **ngay lập tức** hiện một toast ở **góc trên bên phải**, tự tắt sau **5 giây**.
2. Header luôn có **chuông** kèm badge số chưa đọc. Bấm chuông mở dropdown để xem các thông báo.

## Nhận realtime: theo đúng mẫu `services/creditHub.ts`

`creditHub` là kết nối toàn cục, đã kết nối sẵn khi đăng nhập; các sự kiện giải đấu đang được đăng ký ở đây (`conn.on("CompetitionStarted", ...)` + `onCompetitionStarted(listener)` trả về hàm hủy).

- Thêm `conn.on("NotificationCreated", (data: NotificationDto) => this.emitNotificationCreated(data))` và public `onNotificationCreated(listener): () => void`, cùng kiểu với `onCompetitionStarted`.
- Thêm hook `useNotificationCreated(handler)` cạnh `hooks/useCompetitionStarted.ts`, cùng mẫu `useRef` + `useEffect`.
- Payload là một `NotificationDto`:
  `{ notificationId: number, type: string, title: string, message: string, link: string | null, data: object | null, isRead: boolean, createdAt: string (ISO UTC), readAt: string | null }`

## Store dùng chung cho toast và chuông

Tạo một context/store nhỏ (ví dụ `NotificationProvider`, mount trong `components/layout/DashboardLayout.tsx` cạnh `<CompetitionStartedToast />`) giữ:
- `unreadCount`: lấy từ `GET /api/notifications/unread-count` khi mount, và lấy lại khi `creditHub` kết nối lại;
- `recent`: 10 thông báo mới nhất, tải khi mở dropdown lần đầu;
- trên `NotificationCreated`: tăng `unreadCount`, chèn lên đầu `recent`, đẩy vào hàng đợi toast.

## Toast góc phải (`NotificationToaster`)

- Vị trí `fixed`, `top-4 right-4`, `z-index` cao hơn header và modal. Không che nút chuông: đặt dưới header nếu cần.
- Mỗi toast: icon theo `type`, `title` đậm, `message` tối đa 2 dòng, nút X để đóng.
- **Tự tắt sau 5000 ms.** Hover thì dừng đếm, rời chuột thì đếm lại. Có animation trượt vào và mờ dần ra; tôn trọng `prefers-reduced-motion`.
- Bấm vào toast: gọi `PATCH /api/notifications/{id}/read`, giảm `unreadCount`, `navigate(link)` nếu có link, đóng toast.
- Nhiều thông báo tới cùng lúc: xếp chồng tối đa 3 toast, cái mới ở trên; cái thứ 4 trở đi chờ hàng đợi.
- `role="status"` + `aria-live="polite"`.

## Chuông ở header (`components/layout/DashboardHeader.tsx`, khoảng dòng 462)

Hiện chuông chỉ để trang trí và chấm tím luôn hiện. Thay bằng:
- Badge đỏ hiện số chưa đọc: ẩn khi bằng 0, hiện `9+` khi lớn hơn 9. Chuông rung nhẹ một lần khi có thông báo mới.
- Bấm chuông thì mở/đóng dropdown (popover, khoảng 360px). Bấm ra ngoài hoặc nhấn Esc thì đóng.
  - Header của dropdown: chữ "Thông báo" và nút "Đánh dấu tất cả đã đọc" (`PATCH /api/notifications/read-all`).
  - Danh sách 10 thông báo mới nhất. Mỗi dòng có icon, title, message tối đa 2 dòng, thời gian tương đối ("vừa xong", "5 phút trước"); thông báo chưa đọc có nền nhạt và chấm xanh.
  - Bấm một dòng: đánh dấu đã đọc, `navigate(link)`, đóng dropdown.
  - Có trạng thái loading, lỗi (kèm nút thử lại) và trống ("Chưa có thông báo nào").
  - Cuối dropdown có link "Xem tất cả" tới trang thông báo.
- Trang `notifications`: thêm route vào `DebaterRoutes` và `OrganizerRoutes`. Có tab Tất cả / Chưa đọc, "Tải thêm" theo `hasNextPage`, và nút xóa từng thông báo (`DELETE /api/notifications/{id}`).

## API (`ApiResponse<T>` = `{ success, message, data }`, cần JWT)

| Method | Path | `data` |
|---|---|---|
| GET | `/api/notifications?page=1&pageSize=20&unreadOnly=false` | `{ items, totalCount, page, pageSize, unreadCount, hasNextPage }` (tối đa 50/trang, mới nhất trước) |
| GET | `/api/notifications/unread-count` | `{ unreadCount }` |
| PATCH | `/api/notifications/{id}/read` | `NotificationDto` (404 nếu không phải của mình) |
| PATCH | `/api/notifications/read-all` | `{ updated, unreadCount }` |
| DELETE | `/api/notifications/{id}` | `{ notificationId }` |

## Bỏ toast trùng

`components/competition/common/CompetitionStartedToast.tsx` đang tự bật toast cho giải bắt đầu, trận sẵn sàng, trận có lịch và kết quả trận. BE giờ đã gửi thông báo cho đúng các sự kiện đó, nên **bỏ các toast này** để người dùng không thấy 2 toast cho cùng một việc. Giữ nguyên các handler cập nhật giao diện (`useMyMatchEvents` ở trang giải/trận). Giữ toast cho trọng tài khi AI chấm lỗi (`evaluationStatus` Failed/TimedOut), vì BE không có thông báo cho trường hợp này.

## Icon theo `type`

- Giải đấu: `COMPETITION_STARTED`, `COMPETITION_MATCH_READY`, `COMPETITION_MATCH_SCHEDULED`, `COMPETITION_MATCH_RESULT`, `COMPETITION_REGISTRATION_APPROVED`, `COMPETITION_REGISTRATION_REJECTED`, `COMPETITION_REGISTRATION_REMOVED`, `COMPETITION_PARTICIPANT_ADDED`
- Ban tổ chức: `COMPETITION_REGISTRATION_RECEIVED`, `COMPETITION_REGISTRATION_WITHDRAWN`, `TEAM_REGISTRATION_SUBMITTED`, `COMPETITION_MATCH_AI_REVIEW_READY`
- Đội 2v2: `TEAM_INVITATION_RECEIVED`, `TEAM_INVITATION_ACCEPTED`, `TEAM_INVITATION_DECLINED`, `TEAM_INVITATION_CANCELLED`, `TEAM_MEMBER_LEFT`, `TEAM_MEMBER_REMOVED`, `TEAM_WITHDRAWN`, `TEAM_APPROVED`, `TEAM_REJECTED`, `TEAM_REMOVED`
- Thách đấu 1v1: `CHALLENGE_RECEIVED`, `CHALLENGE_ACCEPTED`, `CHALLENGE_DECLINED`, `CHALLENGE_CANCELLED` (link `/debater/matches?tab=1v1`, riêng `CHALLENGE_ACCEPTED` dẫn thẳng vào phòng `/debater/debate/{id}`). Nếu đang ở tab 1v1 thì nhận `CHALLENGE_*` xong tải lại danh sách thách đấu.
- Ví và gói: `WALLET_TOPPED_UP`, `PACKAGE_PURCHASED`, `DEBATE_PASSES_GRANTED`, `DEBATE_PASS_REFUNDED`
- AI: `AI_REPORT_READY`

`type` lạ thì dùng icon chuông mặc định. Tiêu đề và nội dung đã là tiếng Việt từ BE, không cần dịch.

## Kiểm tra

Đăng nhập 2 tài khoản ở 2 trình duyệt. Tài khoản A mời B vào đội 2v2. Bên B phải:
1. hiện toast góc phải ngay, tự tắt sau 5 giây;
2. chuông tăng lên 1;
3. bấm chuông thấy "Lời mời vào đội", bấm vào thì tới trang giải và badge giảm.

Viết test (vitest, `test/setup.ts` đã mock SignalR) cho: toast tự tắt sau 5s (fake timers), hover thì dừng đếm, nhận `NotificationCreated` thì tăng badge.
