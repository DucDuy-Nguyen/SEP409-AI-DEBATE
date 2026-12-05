# Report 7 — Revised Sections & Full Correction Guide (ADPP)

> Tài liệu này chứa **toàn bộ nội dung đã được sửa chuẩn xác** cho **Report 7 (Final Capstone Project Document — ADPP)**, đồng bộ 100% với:
> - **Bảng chia 5 Workflow mới** (`WF-01` → `WF-05`)
> - **Codebase thực tế** (`Services/SystemService*`, `Gateway`, `AiServices/*`, `FE-Capstone`)
> - **Bộ sơ đồ mới** trong thư mục `docs/` (`function-tree-diagram-en.drawio`, `context-diagram.drawio`, `use-case-diagram.drawio`, `screen-flow-diagram.drawio`, `conceptual-erd.drawio`, `system-architecture.drawio`, `package-diagram.drawio`, `deployment-diagram.drawio`, `WF-02_Class_Diagram.drawio`).

---

## 1. Cover & Chapter I — Project Introduction (Đã sửa)

### 1.1 Project Information
- **Project name:** AI Debate Practice Platform
- **Project code:** ADPP
- **Group name:** GFA26SE115
- **Software Type:** Web Application *(đã bỏ "Mobile App" để khớp LI-04 & BR-11)*

### 2. Product Background & 4. Business Opportunity (Đoạn thanh toán đã sửa)
> Thay các câu cũ về *"prepaid token model / spend tokens"* bằng:
- Advanced AI features and competition hosting are offered through a **prepaid package model**: Debaters and Organizers purchase **Service Packages / Debate Passes** via the **PayOS** payment gateway, and their remaining entitlements (`UserPackageEntitlement`) are tracked and consumed per usage.

### 6.1 Major Features (Bổ sung & đồng bộ)
- **FE-01: User Authentication, Terms & Role-Based Access.** Authenticate and authorize users (`Debater`, `Organizer`, `Judge`, `Administrator`) via Email/Password, OTP, and Google OAuth; enforce Terms of Service acceptance (`/terms/:type` and `OrganizerTermsGate`); maintain audit logs and user notifications.
- **FE-02 & FE-03: Topic Management & Evidence Bank.** Browse/search public debate topics; Administrators manage global topics; Organizers manage competition-scoped topics (`CompetitionTopic`) and build topic Fact Bases (`KnowledgeSource` & `FactCard`) for RAG verification; Debaters search and save evidence.
- **FE-04 – FE-08 & FE-10: AI Debate Practice, Multimodal Interaction, Coaching & Scoring (WF-01).** Configure motion, side, difficulty; debate against AI Opponent (`Case Planning`, `Turn Generation`, `Stance Reviewer`); optional voice/video interaction via **AI Multimodal Service** (`Faster-Whisper STT`, `Deepgram live subtitles`, `Azure AI Speech TTS`, `YuNet + DeepFace`); request Rebuttal Hints & Coaching (from AI Evaluator); receive rubric-based scoring, RAG claim verification, transcripts, and progress tracking.
- **FE-09 & FE-11 – FE-12: Competition Organization, Two-Sided Debate & Judging (WF-02 & WF-03).** Organizers create 1v1 or 2v2 competitions, upload review documents for **Admin Approval**, manage competition topics, review registrations/teams, generate single-elimination brackets, assign judges, prepare match sessions, and issue verifiable certificates. Debaters compete in 1v1/2v2 casual or competition matches (with Match Check-in & SignalR/WebRTC); AI proposes scores and the assigned Judge reviews and finalizes official results.
- **FE-13: Package Purchase & Payment via PayOS (WF-04).** Debaters and Organizers purchase Service Packages / Debate Passes via PayOS checkout; signed HMAC webhooks verify transactions idempotently and activate `UserPackageEntitlement`.

---

## 2. Chapter II — Project Management Plan (Đã sửa)

### 1.1 Scope & Estimation — Table 3 (Sửa "six" → "five" & sửa tổng `240` → `100 man-days`)
The WBS below follows the **five** approved workflows (`WF-01` to `WF-05`). Common account, role, topic, terms, notification, and administration functions are listed as supporting services because all five workflows depend on them.

| # | WBS Item | Complexity | Est. Effort (man-days) |
| :--- | :--- | :--- | :---: |
| 1 | Common Platform Services (Auth, RBAC, Terms, Notifications, Admin) | Supporting | 10 |
| 2 | WF-01 AI Debate Practice and Feedback (Opponent, Multimodal, Hints, Scoring) | Workflow | 26 |
| 3 | WF-02 Debate Competition Organization (Review, Topics, Teams, Bracket) | Workflow | 16 |
| 4 | WF-03 Two-Sided Debate and Result Finalization (P2P, Match, Judge, Certs) | Workflow | 21 |
| 5 | WF-04 Package Purchase & Payment via PayOS | Workflow | 10 |
| 6 | WF-05 Fact Base Development for Debate Topics (RAG) | Workflow | 9 |
| 7 | Testing, Integration, and Handover | Workflow | 8 |
| **Total Estimated Effort (man-days)** | | | **100** |

### 6.3 Tools & Infrastructures — Table 11 (Sửa sai Firebase / Gemini-OpenAI)

| Category | Tools / Infrastructure |
| :--- | :--- |
| Frontend | React, Vite, TypeScript, SignalR Client, WebRTC |
| Backend & Gateway | ASP.NET Core 8 Web API, YARP API Gateway, SignalR, Entity Framework Core |
| AI Services | Python 3.11+, FastAPI, SQLAlchemy, Alembic |
| LLM Provider | Groq API (`openai/gpt-oss-120b`, `openai/gpt-oss-20b`) |
| Speech & Vision | Faster-Whisper (STT), Deepgram (Realtime Subtitles), Azure AI Speech (TTS), YuNet + DeepFace |
| RAG & Embeddings | `BAAI/bge-m3`, PostgreSQL + `pgvector` |
| Databases | Azure SQL Server (`DebatePracticePlatformDB`), PostgreSQL 16 (`:5433`), PostgreSQL + pgvector (`Azure / :5434`) |
| Payment & Auth | PayOS (HMAC Signed Webhook), JWT, Google OAuth 2.0, Gmail SMTP (OTP) |
| Deployment & DevOps | Azure Container Apps (`v2-rag`), Docker, GitHub Actions, GitHub |
| IDEs / Diagramming / PM | Visual Studio Code, Visual Studio, Draw.io, Jira |

---

## 3. Chapter III — Software Requirement Specification (Đã sửa đồng bộ 5 WF mới)

### 2.1 Actors — Table 12 (Thêm `Judge`, đổi `Member` → `Debater`, đồng bộ Context & Use Case Diagram)

| # | Actor | Description |
| :---: | :--- | :--- |
| 1 | **Debater (User)** | Registers/authenticates, explores topics & Evidence Bank, practices with AI or peers (1v1/2v2), joins competitions/teams, purchases packages via PayOS, views history/certificates. |
| 2 | **Organizer** | Accepts organizer terms, creates competitions & submits review documents, manages competition topics/teams/brackets/judges, builds Fact Base (`KnowledgeSource`/`FactCard`), issues certificates. |
| 3 | **Judge** | Assigned to competition matches by the Organizer; reviews debate transcripts, recordings, and AI-proposed scores; confirms or overrides to finalize official match results. |
| 4 | **Administrator** | Manages users & roles (RBAC), reviews/approves/hides/blocks competitions and competition topics, moderates Fact Base & global topics, manages packages/grants, revokes certificates, monitors audit logs & AI events. |
| 5 | **Groq LLM** | External LLM inference API powering AI Opponent, Stance Reviewer, AI Evaluator, Rebuttal Hints, and RAG claim verification. |
| 6 | **Speech Services (Deepgram & Azure AI Speech)** | External speech APIs providing real-time STT subtitles (Deepgram) and neural Vietnamese TTS (Azure AI Speech). |
| 7 | **PayOS** | External payment gateway processing package checkout orders and sending HMAC-signed payment status webhooks. |
| 8 | **Google OAuth & Email (SMTP)** | External identity verification for Google Sign-In and SMTP delivery for OTP & notification emails. |

### 3.1.2 Screen Descriptions & 3.1.3 Screen Authorization — Tables 14 & 15 (Khớp 100% `screen-flow-diagram.drawio`)
- **Bỏ các màn hình không tồn tại:** `Member Dashboard`, `Wallet Overview`, `Buy Token Package`, `Manage Rubrics`, `Manage Topics / Lessons`, `Review Participant Performance`.
- **Thay thế / bổ sung theo đúng `FE-Capstone`:**
  - **Public & Shared:** `Home`, `Sign In`, `Register Role Select`, `Register (Debater / Organizer)`, `Verify OTP`, `Forgot / Reset Password`, `Verify Certificate`, `Terms Page (/terms/:type)`, `Settings (User Code, Terms)`, `Account / Profile`, `Notifications`.
  - **Debater:** `Debater Dashboard`, `Topic Catalog / Search`, `Topic Details`, `Evidence Bank`, `Debate Practice Setup`, `Online Matches (1v1 / 2v2 / Public Rooms)`, `Debate Room (AI / P2P / 2v2 + Voice & AI Coach)`, `Debate Result & AI Feedback`, `Debate History & Progress`, `Competition Catalog`, `Competition Detail` (`Registration Tab (Terms Inline)`, `Team Tab`, `Match Check-in`), `Competition Match Result`, `My Certificates`, `Packages` → `PayOS Checkout` → `Payment Result & History`.
  - **Organizer & Judge:** `Organizer Terms Gate`, `Organizer Dashboard`, `Competition Management`, `Competition Workspace` (`Review Tab`, `Topics Tab`, `Teams Tab`, `Matches & Judges Tab`), `Prepare Session (Select Topic)`, `Watch Live Match`, `Judging Queue`, `Judge / Confirm Match`, `Fact Base (Knowledge Base)`, `Packages (Organizer)`.
  - **Administrator:** `Admin Dashboard`, `Competition Reviews (List / Detail)`, `Competitions (Hide / Lock)` → `Competition Topics (Block)`, `Manage Users & Roles`, `Global Topics & Fact Base`, `Payment & Package Mgmt`, `Certificate Management`, `Audit Logs & AI Monitoring`.

### 3.1.5 Entity Relationship Diagram — Table 17 (Khớp 100% `conceptual-erd.drawio`)
> **Lưu ý hình:** Thay `Figure 5` trong báo cáo bằng ảnh xuất từ [conceptual-erd.drawio](file:///D:/Capstone/docs/conceptual-erd.drawio).

| # | Entity | Description |
| :---: | :--- | :--- |
| 1 | `User` | Stores registered user accounts, user code, credentials, profile, and status. |
| 2 | `Role` | Defines RBAC roles (`Debater`, `Organizer`, `Administrator`). |
| 3 | `RefreshToken` | Stores JWT refresh tokens for authenticated sessions. |
| 4 | `TermsAcceptance` | Immutable record of user acceptance of `PARTICIPANT` or `ORGANIZER` terms versions. |
| 5 | `Notification` | Stores in-app notifications delivered to users. |
| 6 | `AuditLog` | Records administrative and sensitive system actions. |
| 7 | `Topic` | Stores public debate motions (and competition-scoped `CompetitionTopic` with `CompetitionId`, policy acceptance, and admin block status). |
| 8 | `DebateFormat` | Defines structured debate formats and round configurations. |
| 9 | `DebateSession` | Stores debate session metadata, format, topic, and lifecycle status. |
| 10 | `DebateRound` | Represents ordered rounds (`Opening`, `Rebuttal`, `Closing`) inside a session. |
| 11 | `Argument` | Stores submitted arguments with optional `SubmittedByUserId` (`0..1`, null when generated by AI). |
| 12 | `DebateRecording` | Stores audio/video recordings linked to submitted arguments. |
| 13 | `DebateChallenge` | Stores 1v1/2v2 peer debate challenges between users. |
| 14 | `AIJudgement` | Stores AI evaluation scores, explanations, and suggested winner for a session. |
| 15 | `DebateCriteria` | Defines evaluation rubric criteria (`Logic`, `Evidence`, `Relevance`, `Structure`, `Persuasiveness`). |
| 16 | `KnowledgeSource` | Stores uploaded reference documents/URLs per topic in the RAG Fact Base. |
| 17 | `FactCard` | Stores extracted atomic factual claims with `pgvector` embeddings and review status (`Pending`/`Approved`/`Rejected`). |
| 18 | `ClaimVerification` | Stores RAG verification verdicts (`SUPPORTED`/`CONTRADICTED`/`NOT_FOUND`) for claims in an argument. |
| 19 | `FactCitation` | Links a `ClaimVerification` to the supporting or contradicting `FactCard` citations. |
| 20 | `Competition` | Stores competition metadata, lifecycle status, admin review status, and moderation flags (`IsHidden`, `IsBlocked`). |
| 21 | `CompetitionDocument` | Stores organizer review documents and champion certificates attached to a competition. |
| 22 | `CompetitionRegistration` | Stores individual participant registrations and approval status. |
| 23 | `CompetitionTeam` & `CompetitionTeamMember` | Stores 2v2 teams, captain, team status, and member roster. |
| 24 | `CompetitionRound` | Defines elimination rounds in a tournament bracket. |
| 25 | `CompetitionMatch` | Stores scheduled matches, bracket links (`NextMatchId`), linked `DebateSessionId`, and `AssignedJudgeUserId`. |
| 26 | `MatchParticipant` | Stores side assignment (`PRO`/`CON`), participant/team reference, and winner flag per match. |
| 27 | `JudgeScore` | Stores per-criterion judge scores for each `MatchParticipant` in a `CompetitionMatch`. |
| 28 | `TournamentCertificate` | Stores issued, downloadable, verifiable (and revocable) tournament certificates. |
| 29 | `Package` (`ServicePackage`) | Defines purchasable Debater/Organizer service packages and pass quotas. |
| 30 | `UserPackageEntitlement` | Tracks remaining debate passes / competition entitlements owned by a user. |
| 31 | `PaymentTransaction` | Stores PayOS checkout orders, transaction statuses, and verified payment timestamps. |

### 3.3 – 3.7 Functional Requirements theo đúng 5 Workflows mới
- **3.3 WF-01: AI Debate Practice and Feedback** *(gộp 3.3 + 3.4 + 3.5 cũ)*:
  - `3.3.1` Configure and Start AI Debate Session (check `UserPackageEntitlement` / debate pass).
  - `3.3.2` Conduct Timed Rounds with AI Opponent & Multimodal Interaction (`Faster-Whisper STT`, `Deepgram live subtitles`, `Azure AI Speech TTS`, `YuNet + DeepFace` delivery analysis).
  - `3.3.3` Request Rebuttal Hints & Coaching (via AI Evaluator `coaching.py`).
  - `3.3.4` AI Rubric Evaluation, RAG Evidence Check & Progress Tracking.
- **3.4 WF-02: Debate Competition Organization** *(từ 3.7.1 cũ + bổ sung đầy đủ)*:
  - `3.4.1` Accept Organizer Terms (`OrganizerTermsGate`) & Create Competition Draft.
  - `3.4.2` Upload Review Documents & Admin Competition Review (`Submit`, `Withdraw`, `Approve`, `Reject`; Admin `Hide/Block`).
  - `3.4.3` Manage Competition Topics (`Create`, `Update`, `Delete`, policy confirmation, Admin `Block/Unblock`).
  - `3.4.4` Open Registration, Individual/Team (2v2) Registration & Invitations (with inline Participant Terms acceptance).
  - `3.4.5` Close Registration, Generate Single-Elimination Bracket & Assign Judges on `CompetitionMatch`.
- **3.5 WF-03: Two-Sided Debate and Result Finalization** *(gộp 3.6 + 3.7.2 cũ)*:
  - `3.5.1` Casual P2P Debate (1v1 / 2v2 / Public Rooms / Challenges).
  - `3.5.2` Competition Match Preparation (Organizer selects `CompetitionTopic`), Match Check-in & Live Debate Room (SignalR + WebRTC).
  - `3.5.3` Post-Match AI Evaluation & Judge Review / Finalization (`Accept AI`, `Override with reason`, `Manual Finalize`).
  - `3.5.4` Winner Advancement, Champion Recording & Certificate Issuance / Public Verification.
- **3.6 WF-04: Package Purchase and Payment via PayOS** *(từ 3.8 cũ, bỏ Wallet/Token)*:
  - `3.6.1` Select Service Package / Debate Passes & Create PayOS Payment Order.
  - `3.6.2` Process HMAC-Signed PayOS Webhook (idempotent verification) & Activate `UserPackageEntitlement`.
  - `3.6.3` View Entitlement Balance & Payment History.
- **3.7 WF-05: Fact Base Development for Debate Topics (RAG)** *(mới bổ sung vào Chapter III)*:
  - `3.7.1` Upload & Manage `KnowledgeSource` (PDF/TXT/URL or manual facts).
  - `3.7.2` Extract, Embed (`BAAI/bge-m3` → `pgvector`), Filter & Review `FactCard` (`Pending` → `Approved` / `Rejected`).
  - `3.7.3` RAG Evidence Retrieval, `ClaimVerification` & `FactCitation` Display in Feedback Reports and Evidence Bank.

### 5.2 Common Requirements — Table 21 (Sửa lỗi copy-paste dòng #2)
- **#2 `Role-Based Authorization`:** *The system shall enforce role-based access control (`Debater`, `Organizer`, `Judge`, `Administrator`) and ownership checks before allowing access to protected endpoints and administrative actions.*

### 5.3 Application Messages List — Table 22 (Sửa lỗi copy-paste `MSG03` & đồng bộ `MSG14`/`MSG15`)
- **`MSG03`** (`Account registration successful`): `"Account registered successfully. Please verify your email OTP."` *(đã sửa từ `"Update asset(s) successfully."`)*
- **`MSG14`** (`Verified payment activates package`): `"Payment successful. Your package entitlements have been updated."`
- **`MSG15`** (`Insufficient debate passes`): `"You have no remaining debate passes. Please purchase a package to continue."`

---

## 4. Chapter V — Software Design Description (Đã sửa)

### 1.1 System Architecture (Viết lại đoạn văn cho khớp Figure 6 mới!)
ADPP is a web-based debate practice platform supporting four application roles: **Debater**, **Organizer**, **Judge**, and **Administrator**. The React/Vite/TypeScript client communicates through the **YARP API Gateway (:5000)** to the **.NET 8 SystemService (:5001)** and **three independent Python FastAPI services**:
1. **AI Opponent Service (:8002)**: Case Planning, Turn Generation, and Stance Reviewer (`gpt-oss-20b`).
2. **AI Evaluator Service (Azure Container Apps, image `v2-rag`)**: 5-criterion rubric scoring, Rebuttal Hints & Coaching, and RAG Fact-Checking Pipeline.
3. **AI Multimodal Service (:8003)**: Faster-Whisper STT, Deepgram real-time subtitles, Azure AI Speech TTS, and YuNet + DeepFace emotion analysis.

SystemService owns core domain data in **Azure SQL Server** (`DebatePracticePlatformDB`) and real-time room synchronization via **SignalR (`DebateHub`)**. AI Opponent persists state in **PostgreSQL 16 (:5433)**, and AI Evaluator stores RAG embeddings in **PostgreSQL + pgvector (Azure / :5434)**. External integrations include **PayOS** (with HMAC-signed webhook callbacks), **Google OAuth & SMTP**, **Groq**, **Azure AI Speech**, and **Deepgram**. Redis is omitted from the active architecture because `ConnectionStrings:Redis` is unused (in-memory fallback).

### 1.2.4 Package Descriptions — Table 23 (Bổ sung các package còn thiếu)
Bổ sung các dòng sau vào Table 23:
- `SystemService/Hubs`: SignalR `DebateHub` for real-time debate turns, timers, and WebRTC signaling.
- `SystemService/HostedServices`: Background startup warm-up and scheduled maintenance workers.
- `ai-evaluator-service/app/rag`: RAG pipeline (`chunker`, `embedder`, `retriever`, `claim_extractor`, `verifier`, `store`, `file_parser`).
- `ai-multimodal-service/app/routers`: REST & WebSocket endpoints (`multimodal.py`) for STT, TTS, and delivery analysis.
- `ai-multimodal-service/app/services`: `deepgram_live.py`, `azure_tts.py`, and `analyzer.py` (Faster-Whisper + YuNet + DeepFace).

### 2.1 Database Design — Table 24 (Sửa lỗi copy-paste dòng #43 `JudgeScores`)
- **#43 `JudgeScores`:** Stores per-criterion scores submitted by a judge for a participant in a competition match.
  - **Primary key:** `JudgeScoreId`
  - **Foreign keys:** `CompetitionMatchId → CompetitionMatches(CompetitionMatchId)`, `JudgeUserId → Users(UserId)`, `MatchParticipantId → MatchParticipants(MatchParticipantId)`, `CriteriaId → DebateCriteria(CriteriaId)`, `DebateRoundId → DebateRounds(RoundId)`.
- **Lưu ý hình:** Xóa 1 trong 2 hình trùng `Figure 10` / `Figure 11` (đều là cụm Debate tables) và bỏ `Figure 12` (`SubscriptionPlans`, `PlanBenefits`, `AIHints`, `AIModelConfigs` không có trong DB thật); thay bằng schema thực tế của `SystemDbContext` + PostgreSQL RAG (`knowledge_source`, `fact_card`).

### 3. Detailed Design — Sơ đồ cần thay thế trong Chapter V
- **Figure 16 (`WF-02 Class Diagram`):** Thay bằng [WF-02_Class_Diagram.drawio](file:///D:/Capstone/docs/WF-02_Class_Diagram.drawio) (chọn tab `Compact` để vừa đẹp trang A4).
- **Figure 17 (`SD-03`):** Xóa note `«planned» check Organizer token balance for AI judging` (CMP-17 đã xóa), bổ sung bước `Submit for Admin Review → Approve` trước `OpenRegistration` và bước `Accept Terms`.
- **Figure 13 (`WF-01`) & Figure 21 (`WF-04`):** Bỏ `IWalletService` / `Wallet`, chuyển `RebuttalHintService` sang `AI Evaluator`, đổi `WF-04` sang `ServicePackage` + `UserPackageEntitlement`.

---

## 5. Chapter VI, VII, VIII — Các mục cần dọn sạch trước khi nộp
1. **Chapter VI §5.4 vs Chapter I/III (4 vs 5 tiêu chí):** Ghi rõ chú thích thống nhất: *Rubric sản phẩm gồm 5 tiêu chí (`Logic`, `Evidence`, `Relevance`, `Structure`, `Persuasiveness`); riêng thực nghiệm tương quan trên tập dữ liệu tiếng Anh Dagstuhl-15512 sử dụng 4 chiều tương ứng có sẵn trong nhãn Dagstuhl (`Logic`, `Evidence`, `Relevance`, `Structure`, 25% mỗi chiều).*
2. **Chapter VII — Table 34:** Xóa 3 dòng bị copy-paste lặp lại ở cuối bảng (`Artefact | Frontend web application | Backend SystemService`).
3. **Chapter VII — Kiểm tra link repo Frontend:** Đổi `Front-end-SEP309_ADPP` → `Front-end-SEP409_ADPP` (khớp tên repo thực tế) nếu repo GitHub là `SEP409`.
4. **Điền hoặc xóa toàn bộ placeholder còn sót:**
   - Cover: `Ext Supervisor: Not confirmed`
   - Table 8: `Due Date: dd/MM/yyyy` (và các ô trống)
   - Table 34: `[CHỜ]`, `<Container App URL>`, `<tag>`, `<URL or delete this row>`
   - Table 35 & Step 8: `<CPU / RAM of the clean test machine>`, `<dd/mm/2026> by <name>`
   - Table 39 & Reset demo: `<n> credits / debate passes`
   - Chapter VIII: cập nhật lại bảng `Achievements vs Objectives` theo 5 WF mới và điền số liệu Git commits/PRs thật.

---

## 6. Abstract (Bản hoàn chỉnh chuẩn SEP490 Guideline — 4 ý, không liệt kê công nghệ)

### Abstract
Students and aspiring debaters frequently struggle to practice structured argumentation regularly because finding a matched opponent, receiving consistent rubric-based feedback, and participating in organized tournaments are difficult to access on demand. To address this gap, our team developed the **AI Debate Practice Platform (ADPP)**, a web-based learning and competition platform supporting timed debates against an artificial intelligence (AI) opponent, real-time 1v1 and 2v2 peer debates, rubric-based automated scoring with rebuttal coaching, end-to-end tournament organization with human judge confirmation, prepaid service-package access, and a curated fact base for evidence verification. Across the backend and frontend repositories (342 commits delivered by five team members), all five core workflows (`WF-01` to `WF-05`) were implemented and integrated; automated API testing of the AI Evaluator achieved an average response time of 4.5–4.7 seconds (well within the 20-second target), and deterministic formula-based scoring passed all verified calculation checks. In our exploratory AI quality study on 22 English arguments from the Dagstuhl-15512-ArgQuality benchmark, formula-based rubric scoring achieved a statistically significant Pearson correlation of `r = 0.585` (`p < 0.05`) with human judgement while reducing run-to-run score variance compared to holistic scoring, complemented by Retrieval-Augmented Generation (RAG) claim verification against topic-specific fact cards.

---

## 7. Definitions & Acronyms (Bổ sung đầy đủ các từ viết tắt còn thiếu)

| Acronym | Definition |
| :--- | :--- |
| ADPP | AI Debate Practice Platform |
| AI | Artificial Intelligence |
| API | Application Programming Interface |
| BR | Business Rule |
| CD | Continuous Deployment |
| CI | Continuous Integration |
| ERD | Entity Relationship Diagram |
| FR | Functional Requirement |
| HMAC | Hash-based Message Authentication Code |
| JWT | JSON Web Token |
| LLM | Large Language Model |
| NFR | Non-Functional Requirement |
| OAuth | Open Authorization |
| OBJ | Project Objective |
| OTP | One-Time Password |
| P2P | Peer-to-Peer |
| PR | Pull Request |
| RAG | Retrieval-Augmented Generation |
| RBAC | Role-Based Access Control |
| SDD | Software Design Description |
| SPA | Single-Page Application |
| SRS | Software Requirement Specification |
| STT | Speech-to-Text |
| TC | Test Case |
| TDS | Tabular Data Stream |
| TTS | Text-to-Speech |
| UC | Use Case |
| UI | User Interface |
| WBS | Work Breakdown Structure |
| WF | Workflow |
| WSS | WebSocket Secure |
| YARP | Yet Another Reverse Proxy |

---

## 8. Chapter VIII — Conclusion (Bản hoàn chỉnh chuẩn SEP490 Guideline)

### 1. Achievements vs Objectives
**Running Environment:** Web client (`React/Vite`), `YARP API Gateway (:5000)`, `SystemService (.NET 8, :5001)` connected to `Azure SQL Server`, `AI Evaluator (v2-rag)` deployed on **Azure Container Apps (Indonesia Central)** with `PostgreSQL + pgvector`, and local/host `AI Opponent (:8002)` (`PostgreSQL 16 :5433`) and `AI Multimodal (:8003)`.

| Objective | Target | Result | Status | Evidence |
| :--- | :--- | :--- | :---: | :--- |
| **OBJ-01 (WF-01)** | Deliver timed AI Opponent debate with multimodal input/output, rebuttal coaching, and 5-criterion rubric feedback (≤ 20 s evaluation) | Implemented AI Opponent (Case Plan, Turn Generation, Stance Reviewer), Multimodal (Whisper STT, Deepgram subtitles, Azure TTS, YuNet + DeepFace), Evaluator & Coaching; average evaluation time 4.5–4.7 s; Pearson `r = 0.585` on Dagstuhl-15512 (`n = 22`). | Partly met *(AI Gen DB config DF-05 & full system test re-run)* | Chapter VI §5.1–5.4; `SystemService.Tests`; `ai-evaluator-service` ACA deployment |
| **OBJ-02 (WF-02)** | Enable Organizer competition lifecycle with Terms Gate, Admin Review, Competition Topics, 1v1/2v2 Registrations & Teams, and Single-Elimination Bracket | Implemented full competition workflow (`CompetitionsController`, `CompetitionReviewController`, `CompetitionTopicsController`, `TermsController`, `CompetitionTeamsController`, `CompetitionTournamentController`) and Organizer/Admin UI portals. | Met *(integration tests passing)* | `CompetitionBracketLayoutTests.cs`; `CompetitionDebateIntegrationTests.cs`; FE Organizer & Admin portals |
| **OBJ-03 (WF-03)** | Support 1v1/2v2 peer & competition matches with SignalR/WebRTC, AI scoring proposal, Judge confirmation/override, and verifiable certificates | Implemented `DebateHub` (SignalR), WebRTC ICE/TURN support, Match Check-in, Prepare Session, Judging Queue, Judge Review & Finalization (`Accept / Override / Manual`), and Certificate issuance/verification. | Met *(E2E & integration verified)* | `Phase3AiEvaluationAndFinalizationTests.cs`; `SqlServerCompetitionDebateTests.cs`; `team-2v2-e2e-report.md` |
| **OBJ-04 (WF-04)** | Provide prepaid package purchase via PayOS with HMAC-signed idempotent webhook and entitlement tracking | Implemented `ServicePackagesController`, `PaymentsController`, `MeEntitlementsController`, PayOS checkout + signed webhook verification, and `UserPackageEntitlement` tracking for Debaters and Organizers. | Met *(sandbox & integration verified)* | `CreditTransactionIntegrationTests.cs`; PayOS sandbox verification |
| **OBJ-05 (WF-05)** | Build a RAG Fact Base per topic (`KnowledgeSource` → `FactCard` → `ClaimVerification` → `FactCitation`) and Evidence Bank | Implemented `KnowledgeBaseController`, `EvidenceBankController`, `ai-evaluator-service/app/rag` (`BAAI/bge-m3`, `pgvector`), FactCard review workflow, and citation display in feedback reports. | Met *(deployed in ACA `v2-rag`)* | `ai-evaluator-service` (`v2-rag`); `EvidenceBank` & `KnowledgeBaseManagement` UI |

### 2. Limitations & Future Work

| Limitation | Category | Impact | Priority | Next Step |
| :--- | :--- | :--- | :---: | :--- |
| LLM scoring variance up to 2.0 points on repeated runs (`DF-03`, `DF-04`), exceeding the 0.5-point competition draw margin | Technology / AI Quality | Could alter AI-suggested outcomes in close competition matches if left unreviewed (currently mitigated by mandatory human Judge confirmation) | High | Implement multi-pass ensemble averaging (3x evaluation mean) for competition matches and refine off-topic/short-input guardrails |
| AI evaluation correlation (`r = 0.585`) validated only on English datasets (Dagstuhl-15512, `n = 22`) | Data | Scoring calibration for Vietnamese debate motions is verified qualitatively rather than statistically | High | Collect a Vietnamese human-graded debate benchmark (≥ 100 arguments) with debate coaches and recalibrate rubric prompts |
| Full end-to-end system test suite (94 workflow cases in Report 5 workbook) requires final regression pass after DF-05 deployment fix | Testing | Formal acceptance coverage metrics from the 28/10 baseline (40.7% executed) need final Round 3 sign-off | High | Complete Round 3 execution of all 182 cases against the v1.0 release tag and archive final workbook before defense |

### 3. AI Usage Statement
*Note: Product AI features integrated into ADPP (AI Opponent, AI Evaluator, Rebuttal Coaching, RAG Fact-Checking, Whisper/Deepgram/Azure Speech, YuNet/DeepFace) are part of the software product described in Chapters III and V, separate from development assistance below.*

| Work Item | AI Tool | Extent of Use | Verified By |
| :--- | :--- | :--- | :--- |
| Code drafting & refactoring (boilerplate DTOs, unit test skeletons, UI styling) | GitHub Copilot / ChatGPT | Used to accelerate repetitive boilerplate and test templates; core business rules, state machines, and integrations were authored and debugged by team members | Module owners & PR reviewers (Duy, Phát, Sang, Long, Khoa) |
| Documentation editing & diagram drafting | ChatGPT / Antigravity | Assisted with English phrasing, cross-checking report consistency against source code, and generating initial Draw.io layouts | All 5 team members reviewed against actual FE/BE/DB code |

*Deviations from initial policy:* All AI-generated code and documentation drafts were manually reviewed against Business Rules (`BR-01`–`BR-12`) and verified by running automated tests and inspecting source code before inclusion. All team members are prepared to explain and defend their assigned modules during the capstone defense.

### 4. Individual Contribution
Extracted directly from Git repository history (`git log --all`) across both the Backend (`SEP409-AI-DEBATE`: 194 commits) and Frontend (`Front-end-SEP409_ADPP`: 148 commits) repositories on **04/12/2026** (342 total commits). *Note: Team coordination and task tracking were managed via Jira and branch merges; PR review and Jira issue counts can be supplemented from GitHub Insights / Jira export.*

| Member | Student ID | Main Areas | BE Commits | FE Commits | Total Commits | Additional Evidence |
| :--- | :--- | :--- | :---: | :---: | :---: | :--- |
| Nguyễn Anh Khoa | DE190044 | AI Services (Opponent, Evaluator, RAG, Multimodal), AI Quality & Testing | 80 | 69 | **149** | AI evaluation scripts, `v2-rag` ACA deployment, Report 5 test suite |
| Nguyễn Đức Duy | SE180066 | Project Leadership, Architecture, Auth/RBAC, Admin Review & Terms, Deployment | 65 | 37 | **102** | Project coordination, Gateway/SystemService core, Admin/Organizer integration |
| Huỳnh Thiên Phát | SE180047 | Debate Core, SignalR/WebRTC Rooms, Database Design & Documentation | 25 | 15 | **40** | `DebateHub`, Debate sessions/challenges, ERD & SDD diagrams |
| Nguyễn Phi Long | SE180044 | React Frontend UI/UX, Debater & Organizer Portals, API Integration | 7 | 26 | **33** | `FE-Capstone` pages/components, UI/UX testing |
| Nguyễn Thanh Sang | SE180064 | Competition & Tournament Engine, PayOS Payment & Packages, SRS/Testing | 17 | 1 | **18** | Bracket/Judging backend, PayOS webhook & packages, SRS & test docs |
| **Total** | | | **194** | **148** | **342** | |

### 5. Acceptance Record
**Not applicable** — ADPP is an internal academic capstone project developed at FPT University without an external commercial client. System acceptance and workflow verification (`WF-01` to `WF-05`) are conducted by the capstone supervisor (Mr. Phạm Minh Tâm) and the FPT University Capstone Defense Committee using the live deployed environment and demo dataset documented in Chapter VII.

---

## 9. References (Chuẩn IEEE)

[1] K. Wiegers and J. Beatty, *Software Requirements*, 3rd ed. Redmond, WA, USA: Microsoft Press, 2013.

[2] *Systems and software engineering — Lifecycle profiles for Very Small Entities (VSEs) — Part 5-1-2: Software engineering — Management and engineering guide: Generic profile group: Basic profile*, ISO/IEC 29110-5-1-2:2025, 2025.

[3] H. Wachsmuth, N. Naderi, Y. Hou, Y. Bilu, V. Prabhakaran, T. A. Thijm, G. Hirst, and B. Stein, "Computational Argumentation Quality Assessment in Natural Language," in *Proc. 15th Conf. European Chapter of the Association for Computational Linguistics (EACL)*, Valencia, Spain, Apr. 2017, pp. 176–187. (Dagstuhl-15512-ArgQuality dataset).

[4] N. Slonim et al., "An autonomous debating system," *Nature*, vol. 591, pp. 379–384, Mar. 2021. (IBM Project Debater).

[5] DebateArt, "DebateArt — Online Debate Platform." [Online]. Available: https://www.debateart.com/. [Accessed: Nov. 2026].

[6] Kialo, "Kialo — The Argument Mapping and Debate Site." [Online]. Available: https://www.kialo.com/. [Accessed: Nov. 2026].
