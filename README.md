# ADPP — AI Debate Practice Platform

Nền tảng luyện tranh biện với AI: luyện với AI, phòng 1v1 / 2v2, giải đấu, chứng nhận, thanh toán.

Tài liệu này hướng dẫn cài đặt và chạy **toàn bộ hệ thống trên máy dev** (backend, các AI service, frontend), cấu hình
cần đặt và các lỗi hay gặp.

> Repo này **public**. Không commit giá trị thật nào (khóa, mật khẩu, connection string). Xem [docs/SECRETS.md](docs/SECRETS.md).

---

## 1. Kiến trúc

| Thành phần | Công nghệ | Cổng | Thư mục |
|---|---|---|---|
| Frontend | React + Vite + TypeScript | 5173 | repo riêng `frontend-adpp`, đặt ở `../frontend/frontend-adpp` |
| SystemService (API chính) | ASP.NET Core 8, EF Core, SignalR | 5001 | `Services/SystemService` (+ `.BLL`, `.DAL`, `.Tests`) |
| Gateway | ASP.NET Core 8 + YARP | 5000 | `Gateway` |
| AI Evaluator (chấm điểm, coaching, RAG) | Python, FastAPI | 8000 | `AiServices/ai-evaluator-service` |
| AI Opponent (AI đối thủ) | Python, FastAPI, Alembic | 8002 | `AiServices/ai-opponent-service` |
| AI Multimodal (Whisper, DeepFace, phụ đề realtime, TTS) | Python, FastAPI | 8003 | `AiServices/ai-multimodal-service` |
| DB chính | SQL Server | 1433 | — |
| DB của AI Opponent | PostgreSQL 16 (Docker) | 5433 | `adpp-ai-generation-postgres` |
| DB fact của RAG (tuỳ chọn) | PostgreSQL + pgvector (Docker) | 5434 | `adpp-ai-evaluation-postgres` |

Khi chạy dev, **Vite proxy thẳng** tới từng service (`/api`, `/hubs` → 5001; `/opponent` → 8002; `/evaluate`,
`/coaching` → 8000; `/multimodal` → 8003), nên FE không đi qua Gateway. Gateway dùng khi muốn mô phỏng môi trường
deploy (một cổng 5000 cho mọi API).

Mọi API của SystemService trả về dạng `{ success, message, code?, data }`.

---

## 2. Cài đặt trước

| Công cụ | Phiên bản | Ghi chú |
|---|---|---|
| .NET SDK | 8.x | `dotnet --version` |
| Node.js | 20.19+ hoặc 22.12+ | Vite 8 yêu cầu |
| Python | 3.11 hoặc 3.12 | mỗi AI service một `venv` riêng |
| SQL Server | 2019+ (Developer / Express) + SSMS hoặc `sqlcmd` | hoặc dùng Azure SQL của nhóm (mục 4.2) |
| Docker Desktop | bản mới | Postgres cho AI Opponent / RAG |
| Git | | bật hook quét secret: `git config core.hooksPath .githooks` |

Khóa dịch vụ ngoài (chỉ cần cho tính năng tương ứng):

| Khóa | Dùng cho | Thiếu thì |
|---|---|---|
| `GROQ_API_KEY` (hoặc OpenAI / Anthropic / Gemini) | AI Opponent, AI Evaluator | không có AI đối thủ, không chấm điểm |
| `DEEPGRAM_API_KEY` | phụ đề realtime khi nói | chỉ có chữ sau khi dừng ghi (Whisper) |
| `AZURE_SPEECH_KEY` + `AZURE_SPEECH_REGION` | đọc lượt AI thành giọng nói (TTS) | TTS tắt |
| Google OAuth Client ID | đăng nhập Google | chỉ đăng nhập email/mật khẩu |
| PayOS (`ClientId`, `ApiKey`, `ChecksumKey`) | thanh toán | không mua gói được |
| SMTP (`EmailSettings:Username/Password`) | gửi OTP qua email | không gửi được OTP |
| Cloudflare TURN | gọi đồng đội 2v2 qua mạng khó | chỉ dùng STUN (đa số mạng vẫn được) |

---

## 3. Lấy code

```powershell
mkdir Capstone; cd Capstone
git clone https://github.com/DucDuy-Nguyen/SEP409-AI-DEBATE.git
mkdir frontend; cd frontend
git clone https://github.com/PhiLong2206/Front-end-SEP409_ADPP.git frontend-adpp
cd ..\SEP409-AI-DEBATE
git config core.hooksPath .githooks
```

Cấu trúc thư mục mà `run-all.ps1` mong đợi:

```
Capstone/
├── SEP409-AI-DEBATE/          # repo này
└── frontend/
    └── frontend-adpp/         # repo FE
```

FE ở chỗ khác thì truyền `-FrontendPath <đường dẫn>` cho `run-all.ps1`.

---

## 4. Database

### 4.1 SQL Server local

SystemService **không** dựng được DB từ đầu bằng `dotnet ef database update` (migration cũ hơn model). Dựng bằng script
SQL trong `Scripts/SQL`, chạy theo thứ tự (SSMS hoặc `sqlcmd -S localhost -E -I -i <file>`):

1. `AIDebate-V0.9.sql`: tạo DB `DebatePracticePlatformDB`, schema gốc và dữ liệu gốc (role, format, chủ đề...).
2. `SeedCompetitionTestUsers.sql`: tạo tài khoản test cho mỗi role (xem mục 9). Chạy **trước** bước 4 vì script cần đủ
   4 role cũ.
3. Các script trong `Services/SystemService.DAL/Migrations/Scripts/`:
   `20261128_RefactorPaymentToPackagesAndEntitlements.sql`, rồi `20261128_AddAdminGrantDebatePasses.sql`.
4. Các script có ngày trong `Scripts/SQL`, theo thứ tự tên (`20261129_...` → `20261203_...`), gồm cả
   `20261203_NormalizeRoles.sql` (gộp role về `Admin` / `Organizer` / `Debater`).
5. Dữ liệu mẫu: `TopicCategories-Seed.sql`, `CreditSystem-Update-Seed.sql`.

Mọi script có ngày đều chạy lại an toàn (idempotent). Ngoài ra, mỗi lần khởi động SystemService tự chạy
`SchemaBootstrap`: tạo bảng / cột mới nếu thiếu (không xóa, không sửa dữ liệu). Nếu bootstrap lỗi, log ghi
`Schema bootstrap failed` và cần chạy tay script tương ứng trong `Scripts/SQL`.

Ở môi trường `Development`, SystemService còn tự tạo tài khoản admin test `admin2@test.com` (mật khẩu `Test@12345`).

### 4.2 Dùng DB Azure của nhóm (khuyên dùng khi không muốn dựng DB)

1. Xin người quản lý Azure: tài khoản SQL / Postgres và **mở firewall cho IP của bạn** trên Azure SQL và Azure Postgres.
2. Copy `.azure-db.env.example` thành `.azure-db.env` (đã git-ignore) và điền:

   | Biến | Ý nghĩa | Bắt buộc |
   |---|---|---|
   | `SYSTEM_SQL_CONNECTION` | connection string Azure SQL cho SystemService | nên có (thiếu thì dùng SQL Server local) |
   | `OPPONENT_DATABASE_URL` | `postgresql+asyncpg://...?ssl=require` (DB `ai_generation`) | có |
   | `RAG_DATABASE_URL` | `postgresql://...?sslmode=require` (DB `ai_evaluation`), bật RAG cho evaluator | không |
   | `TEAMCALL_TURN_KEY_ID`, `TEAMCALL_TURN_API_TOKEN` | TURN Cloudflare cho gọi đồng đội (dùng cả khi chạy DB local) | không |

3. Chạy `.\run-all.ps1 -Azure`.

Azure SQL của nhóm là serverless và **tự ngủ** khi không dùng: lần kết nối đầu có thể timeout, làm schema bootstrap
lỗi (`Invalid column name ...`). Đợi 1 phút cho DB thức rồi khởi động lại SystemService.

### 4.3 PostgreSQL cho AI (Docker)

```powershell
# DB của AI Opponent (cổng 5433, tạo sẵn ai_generation và ai_generation_test)
cd AiServices\ai-opponent-service; docker compose up -d; cd ..\..

# Tuỳ chọn: kho fact cho RAG của evaluator (cổng 5434, pgvector)
cd AiServices\ai-evaluator-service; docker compose up -d; cd ..\..
```

Sau lần đầu, `run-all.ps1` (chế độ local) tự `docker start` hai container này.

---

## 5. Cấu hình từng service

### 5.1 SystemService

Nguồn cấu hình theo thứ tự ưu tiên tăng dần: `appsettings.json` → `appsettings.Development.json` (git-ignore) →
**user-secrets** → **biến môi trường** (`Section__Key`, ví dụ `ConnectionStrings__DefaultConnection`).

Đặt giá trị trên máy dev bằng user-secrets (lưu ngoài repo), chạy ở thư mục gốc repo:

```powershell
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost;Database=DebatePracticePlatformDB;Trusted_Connection=True;TrustServerCertificate=True" --project Services/SystemService
dotnet user-secrets set "AiServices:EvaluatorUrl" "http://localhost:8000" --project Services/SystemService
dotnet user-secrets set "GoogleAuth:ClientId" "<client-id>.apps.googleusercontent.com" --project Services/SystemService
dotnet user-secrets list --project Services/SystemService
```

| Khóa | Mặc định / ghi chú |
|---|---|
| `ConnectionStrings:DefaultConnection` | **bắt buộc ngoài Development**. SQL Server có tên instance (ví dụ `localhost\SQLEXPRESS`) thì sửa lại cho đúng máy |
| `ConnectionStrings:Redis` | trống = cache trong RAM (chỉ OTP dùng) |
| `Jwt:Key` | Development dùng khóa dev có sẵn. Ngoài Development **bắt buộc** ≥ 32 byte, khác khóa dev, nếu không service không khởi động |
| `Jwt:Issuer`, `Jwt:Audience`, `Jwt:ExpireMinutes`, `Jwt:RefreshTokenExpireDays` | `AIDebatePlatform`, `AIDebatePlatform`, `60`, `7` |
| `AiServices:EvaluatorUrl` | trống = evaluator trên Azure. Chạy evaluator local thì đặt `http://localhost:8000` |
| `AiServices:OpponentUrl` | trống = `http://localhost:8002` |
| `AiServices:TimeoutSeconds` | `120` |
| `GoogleAuth:ClientId` | phải **trùng** `VITE_GOOGLE_CLIENT_ID` của FE |
| `EmailSettings:*` | SMTP gửi OTP (Gmail: dùng App Password) |
| `PayOS:ClientId`, `PayOS:ApiKey`, `PayOS:ChecksumKey`, `PayOS:FrontendOrigin` | thanh toán; URL trả về dựng từ origin của FE |
| `TeamCall:Cloudflare:TurnKeyId`, `TeamCall:Cloudflare:TurnKeyApiToken` | trống = chỉ STUN |
| `MediaStorage:RootPath` | `{ContentRoot}/App_Data/recordings` |

Swagger: <http://localhost:5001/swagger>.

`run-all.ps1` tự truyền `ConnectionStrings__DefaultConnection` và `AiServices__EvaluatorUrl=http://localhost:8000`
cho SystemService, nên khi chạy bằng script không cần đặt hai khóa đó.

### 5.2 Gateway

`Gateway/appsettings.json`, section `ReverseProxy` (YARP): `/api/**`, `/hubs/**` → SystemService `:5001`;
`/api/opponent/**` → `:8002`; `/api/evaluate/**` → evaluator; `/api/multimodal/**` → `:8003`.
CORS: `Cors:AllowedOrigins` (mặc định `http://localhost:5173`). Cluster `ai-evaluator-cluster` đang trỏ tới evaluator
trên Azure; muốn dùng evaluator local qua Gateway thì đổi `Address` thành `http://localhost:8000/` (không commit thay đổi
này).

### 5.3 AI services (Python)

Mỗi service đọc biến môi trường hoặc file `.env` (git-ignore) trong thư mục của nó. Mọi biến đều có mặc định, chỉ khóa
API là phải tự điền.

Cài đặt (làm cho cả 3 thư mục `ai-opponent-service`, `ai-evaluator-service`, `ai-multimodal-service`). Thư mục môi
trường phải tên là `venv`, vì `run-all.ps1` gọi `.\venv\Scripts\python`:

```powershell
cd AiServices\ai-opponent-service
python -m venv venv
.\venv\Scripts\python -m pip install -r requirements.txt
```

Evaluator muốn bật RAG thì cài thêm `requirements-rag.txt` (tải model `bge-m3`, khởi động lâu hơn).

**`ai-opponent-service/.env`**

```env
LLM_PROVIDER=groq                 # openai | anthropic | gemini | groq
GROQ_API_KEY=<key>
# GROQ_MODEL=openai/gpt-oss-120b  (mặc định)
# DATABASE_URL=postgresql+asyncpg://adpp:adpp@localhost:5433/ai_generation   (mặc định)
```

Lần đầu (và sau mỗi lần có migration mới) chạy migration:

```powershell
cd AiServices\ai-opponent-service
.\venv\Scripts\python -m alembic upgrade head
```

**`ai-evaluator-service/.env`**

```env
LLM_PROVIDER=groq
GROQ_API_KEY=<key>
# GROQ_MODEL=llama-3.3-70b-versatile   (mặc định)
# RAG_ENABLED=false                    (mặc định; true cần RAG_DATABASE_URL và requirements-rag.txt)
# RAG_DATABASE_URL=postgresql://adpp:adpp@localhost:5434/ai_evaluation
```

**`ai-multimodal-service/.env`** (copy từ `.env.example`)

```env
DEEPGRAM_API_KEY=<key>            # phụ đề realtime
AZURE_SPEECH_KEY=<key>            # TTS (cần cả region)
AZURE_SPEECH_REGION=<region>
# EVALUATOR_SERVICE_URL=http://localhost:8000   (mặc định là evaluator trên Azure)
# WHISPER_MODEL_SIZE=small  WHISPER_DEVICE=cpu  WHISPER_COMPUTE_TYPE=int8
```

Lần chạy đầu, multimodal tải model Whisper / DeepFace nên mất vài phút.

Chi tiết từng service: `README.md` trong thư mục của nó.

### 5.4 Frontend

Copy `.env.example` thành `.env` trong `frontend-adpp`:

| Biến | Giá trị dev | Ghi chú |
|---|---|---|
| `VITE_API_BASE_URL` | `/api` | qua proxy Vite tới 5001 |
| `VITE_AI_OPPONENT_URL` | `/opponent` | proxy tới 8002 |
| `VITE_AI_EVALUATOR_URL` | `/evaluate` | proxy tới 8000 |
| `VITE_AI_MULTIMODAL_URL` | `/api/multimodal` | proxy tới 8003 (có WebSocket) |
| `VITE_GOOGLE_CLIENT_ID` | Client ID Google | trùng `GoogleAuth:ClientId` của BE |
| `VITE_DEBATE_LEAVE_ENABLED` | `true` | |
| `VITE_AI_TURN_STREAM` | (bỏ trống) | `false` = chờ cả lượt AI thay vì stream |
| `VITE_FRONTEND_BASE_URL` | (bỏ trống) | origin dùng trong QR xác minh chứng nhận; trống = `window.location.origin` |
| `VITE_SIGNALR_URL`, `VITE_AI_COACHING_URL` | (bỏ trống) | chỉ đặt khi deploy tách domain |

```powershell
cd ..\frontend\frontend-adpp
npm install
```

Đăng nhập Google: trong Google Cloud Console, OAuth Client phải có `http://localhost:5173` trong
*Authorized JavaScript origins*.

---

## 6. Chạy

### 6.1 Một lệnh (Windows, khuyên dùng)

Ở thư mục gốc repo:

```powershell
.\run-all.ps1                # DB local: SQL Server localhost + Postgres Docker
.\run-all.ps1 -Azure         # DB Azure, đọc .azure-db.env
.\run-all.ps1 -NoFrontend    # không chạy FE
.\run-all.ps1 -Stop          # tắt mọi service đã chạy bằng script
```

Mỗi service mở một cửa sổ PowerShell riêng (đóng cửa sổ là tắt service). Đợi khoảng 60 giây rồi mở:

| | URL |
|---|---|
| Frontend | <http://localhost:5173> |
| SystemService Swagger | <http://localhost:5001/swagger> |
| AI health | <http://localhost:8002/health> · <http://localhost:8000/health> · <http://localhost:8003/health> |

PowerShell chặn script thì chạy một lần: `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`.

### 6.2 Chạy tay từng service

```powershell
# AI (mỗi lệnh một terminal, đứng ở thư mục service)
.\venv\Scripts\python -m uvicorn app.main:app --port 8002 --reload   # ai-opponent-service
.\venv\Scripts\python -m uvicorn app.main:app --port 8000 --reload   # ai-evaluator-service
.\venv\Scripts\python -m uvicorn app.main:app --port 8003            # ai-multimodal-service

# SystemService (thư mục gốc repo)
dotnet run --project Services/SystemService --urls http://localhost:5001

# Gateway (tuỳ chọn)
cd Gateway; dotnet run

# Frontend
cd ..\frontend\frontend-adpp; npm run dev
```

### 6.3 Docker cho AI services (tuỳ chọn)

```powershell
docker compose -f docker-compose.ai.yml up -d --build
```

Chạy Postgres + 3 AI service trong container (CPU), đọc `.env` của từng service. Compose này dùng lại volume DB của
`ai-opponent-service/docker-compose.yml`, nên chạy compose đó ít nhất một lần trước.

---

## 7. Test

```powershell
# Backend (.NET, xUnit, EF InMemory)
dotnet test Services/SystemService.Tests
dotnet test Services/SystemService.Tests --filter "FullyQualifiedName~Certificate"   # một nhóm

# AI service (trong thư mục service)
.\venv\Scripts\python -m pytest

# Frontend
npm test          # vitest
npm run lint      # oxlint
```

Test của AI Opponent cần Postgres dev đang chạy (DB `ai_generation_test`).

---

## 8. Lỗi hay gặp

| Triệu chứng | Nguyên nhân / cách sửa |
|---|---|
| `error MSB4062` khi `dotnet run` / `dotnet build` trong terminal VS Code | C# Dev Kit gài biến môi trường MSBuild. `run-all.ps1` đã tự xóa. Chạy tay thì mở terminal ngoài VS Code, hoặc: `Remove-Item Env:CustomAfterMicrosoftCommonTargets, Env:CustomAfterMicrosoftCommonCrossTargetingTargets, Env:EnableProjectDataOnBuild, Env:EnableProjectDataInProjectFolder` |
| SystemService không kết nối được DB | `appsettings.json` có connection string tới instance khác máy bạn: ghi đè bằng user-secrets / biến môi trường (mục 5.1) |
| `Invalid column name ...` / `Schema bootstrap failed` | DB Azure đang ngủ lúc khởi động: đợi rồi khởi động lại SystemService; hoặc chạy tay script trong `Scripts/SQL` |
| `Cổng đang bận` khi chạy `run-all.ps1` | `.\run-all.ps1 -Stop` rồi chạy lại |
| `dotnet build` báo file bị khóa (`SystemService.dll`) | SystemService đang chạy: tắt trước khi build / test |
| Đăng nhập Google lỗi | `VITE_GOOGLE_CLIENT_ID` ≠ `GoogleAuth:ClientId`, hoặc thiếu origin `http://localhost:5173` trong Google Console |
| AI không trả lời / không chấm điểm | thiếu `GROQ_API_KEY` trong `.env`; xem cửa sổ của service, kiểm tra `/health` |
| Không có chữ khi đang nói | thiếu `DEEPGRAM_API_KEY` trong `.env` của multimodal (`run-all.ps1` có báo) |
| FE thiếu proxy `/multimodal` | có file `vite.config.js` cũ che `vite.config.ts`: xóa `vite.config.js` |
| Kết nối Azure bị từ chối | IP của bạn chưa được mở firewall trên Azure SQL / Postgres |

---

## 9. Tài khoản test (chỉ DB dev)

| Email | Mật khẩu | Nguồn |
|---|---|---|
| `admin2@test.com` | `Test@12345` | tự tạo khi SystemService chạy ở Development (`Scripts/SQL/SeedAdmin2.sql`) |
| `admin@test.com`, `lecturer@test.com`, `member@test.com`, `moderator@test.com` | hỏi nhóm (script chỉ lưu hash BCrypt) | sau `20261203_NormalizeRoles.sql`: lecturer → Organizer, member → Debater |

---

## 10. Tài liệu thêm

- [docs/SECRETS.md](docs/SECRETS.md): nơi đặt secret, chặn secret trước khi push, xử lý khi lỡ commit.
- [Services/SystemService/README.md](Services/SystemService/README.md): luồng chấm điểm phiên tranh biện, timeout, lưu ý deploy.
- `AiServices/*/README.md`: chi tiết từng AI service (API, prompt, RAG, test).
- `docs/`: thiết kế, API giải đấu, báo cáo test.
