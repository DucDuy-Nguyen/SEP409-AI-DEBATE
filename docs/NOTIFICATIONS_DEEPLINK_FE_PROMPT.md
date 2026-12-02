# Prompt FE: bấm thông báo mở đúng trang và đúng tab

Apply Apple design skill.

BE giờ gửi `link` của thông báo kèm tab cụ thể. Toast, dropdown chuông và trang `notifications` đã gọi `navigate(n.link)` (qua `isInternalLink`), nên giữ nguyên phần đó. Việc cần làm là để mỗi trang đích **mở đúng tab theo URL, kể cả khi người dùng đang đứng sẵn ở trang đó**.

## Link BE gửi

| Loại thông báo | Link |
|---|---|
| `COMPETITION_STARTED`, `COMPETITION_MATCH_SCHEDULED` | `/debater/competitions/{id}?tab=schedule` |
| `COMPETITION_REGISTRATION_APPROVED/REJECTED/REMOVED`, `COMPETITION_PARTICIPANT_ADDED` | `/debater/competitions/{id}?tab=registration` |
| Mọi `TEAM_*` của người học | `/debater/competitions/{id}?tab=teams` |
| `COMPETITION_REGISTRATION_RECEIVED/WITHDRAWN` (ban tổ chức) | `/organizer/competitions/{id}/registrations` |
| `TEAM_REGISTRATION_SUBMITTED` (ban tổ chức) | `/organizer/competitions/{id}/teams` |
| `WALLET_TOPPED_UP`, `PACKAGE_PURCHASED` | `/debater/payments?tab=payment-history` (gói Organizer: `/organizer/payments?tab=payment-history`) |
| `DEBATE_PASSES_GRANTED`, `DEBATE_PASS_REFUNDED` | `/debater/payments?tab=usage-history` |
| `CHALLENGE_*` | `/debater/matches?tab=1v1`; riêng `CHALLENGE_ACCEPTED` là `/debater/debate/{sessionId}` |
| Không đổi | `COMPETITION_MATCH_READY` → `/debater/debate/{sid}`, `COMPETITION_MATCH_RESULT` → `…/matches/{mid}/result`, `AI_REPORT_READY` → `/debater/debate/{sid}/result`, `COMPETITION_MATCH_AI_REVIEW_READY` → `/organizer/competitions/{id}/matches/{mid}/review` |

Thông báo cũ trong DB có thể vẫn còn link không có tab. Khi đó trang mở tab mặc định như hiện nay.

## Cần sửa

1. **`pages/debater/Payments/Payments.tsx`**: `activeTab` hiện chỉ đọc `searchParams.get("tab")` một lần trong `useState(() => …)`. Thêm `useEffect` theo `searchParams.get("tab")`: khi giá trị trong URL khác `activeTab` thì `setActiveTab(normalizeTab(...))`. Cách làm giống `CompetitionDetailPage.tsx` (biến `urlTab`). Không được làm hỏng phần xử lý `orderCode`/`status` của PayOS ở cùng trang.
2. **Kiểm tra lại** (đang đúng, chỉ cần test): `CompetitionDetailPage.tsx` đổi tab khi `?tab=` đổi lúc đang ở trang; `OrganizerCompetitionDetail.tsx` đọc `/:tab`, tab bị ẩn với giám khảo thì quay về overview; `Matches.tsx` đọc `?tab=1v1`.
3. **Đóng popover chuông trước khi navigate** (đang làm, giữ nguyên). Nếu `link` rỗng hoặc không hợp lệ thì chỉ đánh dấu đã đọc, không navigate.
4. **Tab `teams`/`registration` không tồn tại với loại giải** (ví dụ giải cá nhân không có tab `teams`): trang đang tự rơi về `overview`. Giữ hành vi này, không báo lỗi.

## Test (vitest)

- Payments: render ở `?tab=debater`, đổi URL sang `?tab=payment-history` → tab "Lịch sử thanh toán" được chọn.
- NotificationBell: bấm một dòng có link `/debater/competitions/5?tab=teams` → `navigate` được gọi với đúng chuỗi đó, popover đóng.
- Bấm dòng có `link: null` → không navigate, vẫn gọi đánh dấu đã đọc.
