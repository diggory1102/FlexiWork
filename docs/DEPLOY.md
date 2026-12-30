# Triển khai FlexiWork lên cloud

| Thành phần | Nền tảng | Gói |
|---|---|---|
| CSDL MySQL | **TiDB Cloud** (tương thích MySQL 8) | Starter (free) — 5 GiB, 50 triệu RU/tháng |
| Backend API (Docker) + Redis | **Render** (Blueprint `render.yaml`) | Free |
| Web Admin | **Vercel** | Hobby (free) |
| Gửi email | **Brevo** (HTTP API) | Free — 300 email/ngày |
| Lưu ảnh | **Cloudinary** | Free |
| App di động | **Expo EAS Build** | Free — làm ở Task 3.4 |
| Nhận diện khuôn mặt (Face ID) | **Chạy ngay trong Backend** (ONNX Runtime + mô hình InsightFace buffalo_sc) | Không cần dịch vụ riêng — mô hình tự tải khi build Docker |
| Giữ Backend luôn thức | **UptimeRobot** | Free — kiểm tra 5 phút/lần |
| Tìm tọa độ chi nhánh | **Geoapify** (ô "Tìm vị trí" gợi ý khi gõ). Backend còn API tra theo địa chỉ bằng **Nominatim**, Web hiện không dùng | Free — Geoapify 3.000 yêu cầu/ngày, cần API key; Nominatim không cần đăng ký |
| Trợ lý AI (chatbot) | **Ollama + Qwen2.5 7B chạy trên máy cá nhân**, nối ra Render qua **Cloudflare Tunnel** | Miễn phí — Render free không đủ RAM chạy mô hình nên mô hình ở máy bạn (Bước 8) |

> **Phân bổ chức năng AI (đã chốt 15/11/2026):** Hugging Face Spaces không còn chạy được Docker miễn phí (cần gói PRO) → nhận diện khuôn mặt chạy **trong backend** bằng ONNX Runtime (đo với giới hạn của Render free 0,1 CPU / 512 MB: ~0,6–0,85 giây mỗi lần, backend dùng ~151 MB RAM). Chatbot do backend gọi Ollama (Qwen) chạy trên máy cá nhân. Chấm điểm nguy cơ nghỉ việc là tác vụ nền của backend. Render chỉ chạy **một** web service (750 giờ free/tháng ≈ đủ cho 1 service chạy 24/7).

> **Nguyên tắc bảo mật:** repo GitHub đang để công khai → mọi mật khẩu, khóa API chỉ được dán vào trang quản trị của từng dịch vụ, **không** ghi vào file trong repo.

Làm lần lượt theo thứ tự dưới đây (bước sau cần thông tin của bước trước). Đánh dấu ✅ khi xong.

---

## Bước 1 — CSDL MySQL trên TiDB Cloud

> Aiven đã ngừng gói MySQL miễn phí (11/2026). **TiDB Cloud Starter** dùng giao thức MySQL 8 nên backend giữ nguyên `MySqlConnector` và các câu SQL — bộ test tích hợp (33/33) đã chạy đạt trên TiDB v8.5.

1. Đăng ký <https://tidbcloud.com> (đăng nhập bằng GitHub/Google).
2. **Create Instance** (một số giao diện ghi *Create Cluster*) → chọn gói **Starter** (Free) → Cloud Provider **AWS**, Region **Singapore (ap-southeast-1)** → tên `flexiwork` → **Create**. Chờ trạng thái **Available** (vài chục giây).
3. Trong trang instance bấm **Connect** (góc trên bên phải):
   - Connection Type: **Public**, Connect With: **General**.
   - Bấm **Generate Password** → ghi lại ngay `HOST` (dạng `gateway01.ap-southeast-1.prod.aws.tidbcloud.com`), `PORT` (**4000**), `USERNAME` (dạng `xxxxxxxx.root` — **có cả phần tiền tố trước `.root`**) và `PASSWORD`. Mật khẩu **chỉ hiện một lần**; quên thì bấm *Reset Password*.
4. Khởi tạo bảng bằng MySQL client trên máy (PowerShell, đứng ở thư mục gốc repo). Thay `<HOST>`, `<USERNAME>`:

   ```powershell
   $mysql = "C:\Program Files\MySQL\MySQL Server 8.0\bin\mysql.exe"
   cd FW.Backend\FW.Infrastructure\Database
   & $mysql --host=<HOST> --port=4000 --user=<USERNAME> -p --ssl-mode=REQUIRED --default-character-set=utf8mb4 `
       -e "source flexiwork_schema.sql; source flexiwork_seed_production.sql;"
   ```
   Nhập mật khẩu TiDB khi được hỏi. Script tự tạo database `flexiwork_db`. Kiểm tra:
   ```powershell
   & $mysql --host=<HOST> --port=4000 --user=<USERNAME> -p --ssl-mode=REQUIRED -e "USE flexiwork_db; SHOW TABLES; SELECT role_name FROM roles;"
   ```
   *Cách khác — MySQL Workbench:* **+** tạo kết nối mới → Hostname `<HOST>`, Port `4000`, Username `<USERNAME>` → tab **SSL**: *Use SSL* = **Require** → **Test Connection** → mở (File → Open SQL Script) và chạy (⚡) lần lượt `flexiwork_schema.sql`, `flexiwork_seed_production.sql`.

   > ⚠️ `flexiwork_schema.sql` **xóa và tạo lại toàn bộ bảng** — chỉ chạy **một lần** lúc khởi tạo. `flexiwork_seed_production.sql` chỉ thêm vai trò và loại đơn, **không có tài khoản mẫu** (tài khoản `Admin@123` của `flexiwork_seed.sql` chỉ dùng trên máy dev).

5. Chuỗi kết nối cho Render (Bước 4):
   ```
   Server=<HOST>;Port=4000;Database=flexiwork_db;User=<USERNAME>;Password=<PASSWORD>;SslMode=Required;AllowUserVariables=True;CharSet=utf8mb4;
   ```

   Khác biệt nhỏ so với MySQL cần biết: TiDB **bắt buộc SSL** (thiếu `SslMode=Required` sẽ bị từ chối); ID tự tăng có thể **nhảy cóc** (1, 2, 30001…) — đúng thiết kế phân tán của TiDB, không phải lỗi, nên không dùng ID để sinh mã hiển thị.

## Bước 2 — Email trên Brevo

Render gói miễn phí chặn cổng SMTP, nên backend gửi email qua HTTP API của Brevo.

1. Đăng ký <https://www.brevo.com> (gói Free).
2. **Senders, Domains & Dedicated IPs → Senders → Add a sender**: dùng email của bạn (VD Gmail riêng cho dự án) và bấm link xác minh Brevo gửi về.
3. **SMTP & API → API Keys → Generate a new API key**, đặt tên `flexiwork-render`, sao chép khóa (`xkeysib-…`) — chỉ hiện một lần.

## Bước 3 — Lưu ảnh trên Cloudinary

1. Đăng ký <https://cloudinary.com> (gói Free).
2. Trang **Dashboard / API Keys** ghi lại `Cloud name`, `API Key`, `API Secret`.

## Bước 4 — Backend trên Render

1. Đăng ký <https://render.com> bằng tài khoản GitHub có repo `FlexiWork`.
2. **New → Blueprint** → chọn repo `diggory1102/FlexiWork` → Render đọc `render.yaml` và đề xuất tạo `flexiwork-api` (web) + `flexiwork-cache` (Key Value / Redis).
3. Điền các biến được hỏi:

   | Biến | Giá trị |
   |---|---|
   | `ConnectionStrings__DefaultConnection` | Chuỗi kết nối ở Bước 1.5 |
   | `Cors__AllowedOrigins__0` | Tạm điền `https://flexiwork.vercel.app` — sửa lại sau Bước 5 nếu Vercel cấp domain khác |
   | `Brevo__ApiKey` | Khóa API Bước 2.3 |
   | `Brevo__SenderEmail` | Email người gửi đã xác minh ở Bước 2.2 |
   | `Cloudinary__CloudName` / `__ApiKey` / `__ApiSecret` | Bước 3 |
   | `Bootstrap__AdminEmail` | Email đăng nhập Quản trị viên đầu tiên (nên là email thật của bạn) |
   | `Bootstrap__AdminPassword` | Mật khẩu mạnh **khác** `Admin@123` (≥ 8 ký tự, có chữ và số) |

   `JwtSettings__Secret` được Render tự sinh ngẫu nhiên; `Redis__ConnectionString` tự lấy từ `flexiwork-cache`.
4. **Apply** → chờ build Docker (lần đầu ~5–8 phút) → trạng thái **Live**.
5. Kiểm tra: mở `https://flexiwork-api.onrender.com/api/healthcheck` (thay bằng URL Render cấp) → thấy `"Healthy"`. Mở tiếp `.../api/healthcheck/ready` → `"Ready"` nghĩa là CSDL và Redis trả lời được (HTTP 503 kèm `database` / `cache` là thành phần đang lỗi). Swagger tắt trên cloud; khi cần trình bày API: Render → `flexiwork-api` → **Environment** → đổi `Swagger__Enabled` thành `true` → mở `https://flexiwork-api.onrender.com/`, xong thì đổi lại `false`.
6. Tab **Logs** phải có dòng `Đã tạo tài khoản Quản trị viên đầu tiên: <email>` ở lần khởi động đầu.

> Gói free tự **ngủ sau ~15 phút** không có truy cập; lần truy cập kế tiếp chờ 30–60 giây. Trước buổi demo/bảo vệ hãy mở trước vài phút.

## Bước 5 — Web Admin trên Vercel

1. Đăng ký <https://vercel.com> bằng GitHub → **Add New → Project** → import repo `FlexiWork`.
2. **Root Directory**: `FW.Frontend/web` (Framework tự nhận **Vite**).
3. **Environment Variables**:

   | Biến | Giá trị |
   |---|---|
   | `VITE_API_BASE_URL` | `https://flexiwork-api.onrender.com/api` (URL Render của bạn + `/api`) |
   | `VITE_HUB_BASE_URL` | `https://flexiwork-api.onrender.com/hubs` |

4. **Deploy**. Ghi lại domain Vercel cấp (VD `https://flexiwork-xxxx.vercel.app`).
5. Nếu domain khác giá trị đã điền ở Bước 4.3: vào Render → `flexiwork-api` → **Environment** → sửa `Cors__AllowedOrigins__0` → **Save** (Render tự deploy lại).
6. Mở domain Vercel → đăng nhập bằng tài khoản Bootstrap ở Bước 4.3 → tạo chi nhánh, phòng ban, chức vụ, nhân viên. Nhân viên mới sẽ nhận email mời từ Brevo.

Từ đây mỗi lần `git push` lên `main`: Vercel tự build Web; Render tự build Backend khi có thay đổi trong `FW.Backend/`.

## Bước 6 — Giữ Backend luôn thức (UptimeRobot) — làm được ngay

Render gói free ngủ sau ~15 phút không có truy cập. Một service chạy cả tháng ≈ 744 giờ, vừa trong 750 giờ free — nên **chỉ để duy nhất `flexiwork-api` trên Render** (không tạo thêm web service khác).

> **Quyết định (19/11/2026):** chưa bật bước này ngay — giữ API thức 24/7 dùng gần hết 750 giờ free của tháng. Bật **sát ngày báo cáo** (hoặc chỉ đánh thức Render bằng cách mở `https://flexiwork-api.onrender.com/api/healthcheck` khoảng 5 phút trước buổi demo; lần gọi đầu sau khi ngủ mất ~50 giây), rồi **Pause** sau khi xong.

1. Đăng ký <https://uptimerobot.com> (gói Free).
2. **New Monitor** → Type **HTTP(s)** → URL `https://flexiwork-api.onrender.com/api/healthcheck/ready` → Interval **5 minutes** → **Create**. Đường dẫn `/ready` giữ API thức và báo cả khi CSDL hoặc Redis hỏng; Render vẫn dùng `/api/healthcheck` (chỉ kiểm tra tiến trình) để một lỗi CSDL không làm API bị khởi động lại liên tục.
3. Nếu Render báo sắp hết giờ free trong tháng (Billing → Usage): tạm **Pause** monitor; API vẫn chạy, chỉ quay lại cơ chế ngủ.

## Bước 7 — Nhận diện khuôn mặt (Task 2.4) — không cần cấu hình thêm

Nhận diện khuôn mặt chạy ngay trong `flexiwork-api` bằng ONNX Runtime với bộ mô hình InsightFace **buffalo_sc** (SCRFD phát hiện mặt + ArcFace MobileFaceNet trích vector 512 chiều). Dockerfile tự tải mô hình (~16 MB, kiểm tra mã băm SHA-256) ở stage `models` — Render build lâu hơn khoảng 1 phút, không cần biến môi trường nào.

- **Chạy trên máy:** tải mô hình một lần: `powershell -ExecutionPolicy Bypass -File FW.Backend\scripts\download-face-models.ps1` (file `.onnx` không lưu trong repo).
- **Tham số** (section `FaceRecognition`, đổi trên Render bằng biến `FaceRecognition__MatchThreshold`…): ngưỡng khớp khi chấm công mặc định `0.35`, ngưỡng chặn đăng ký trùng khuôn mặt `FaceRecognition__DuplicateThreshold` mặc định `0.35` (thực tế không bao giờ cao hơn ngưỡng khớp), kích thước ảnh phát hiện `640`. Căn cứ chọn ngưỡng và cách đo lại bằng ảnh của nhóm: `docs/thu-nghiem/FACE_THRESHOLD.md`.
- Mô hình InsightFace chỉ dùng cho nghiên cứu / phi thương mại — phù hợp phạm vi khóa luận.

## Bước 7b — Gợi ý địa điểm khi gõ (Geoapify) — tùy chọn

Form chi nhánh (Web) có ô **Tìm vị trí** gợi ý ngay khi gõ. Nominatim (dùng cho API `GET /api/branches/geocode`) **cấm** dùng cho gợi ý khi gõ, nên phần này dùng **Geoapify** (dữ liệu OpenStreetMap, gói Free 3.000 yêu cầu/ngày, không cần thẻ). Chưa có key thì ô này báo "Chưa cấu hình"; vẫn đặt được tâm bằng cách nhập Vĩ độ / Kinh độ hoặc bấm "Vị trí hiện tại".

1. Đăng ký <https://myprojects.geoapify.com> (đăng nhập bằng Google/GitHub được) → **Create a project** tên `flexiwork` → mở project → **API Keys**: copy key có sẵn.
2. (Khuyến nghị) trong trang key, giới hạn **chỉ cho API "Geocoding / Address Autocomplete"**.
3. Render → `flexiwork-api` → **Environment** → thêm `Geocoding__GeoapifyApiKey` = key vừa copy → **Save** (Render tự deploy lại).
4. Chạy trên máy: thêm vào `FW.Backend/FW.API/appsettings.Development.json` (file đã gitignore): `"Geocoding": { "GeoapifyApiKey": "..." }`.

> Key chỉ nằm ở backend (không gửi xuống trình duyệt); HttpClient gọi Geoapify đã tắt log để key không lọt vào log Render. Gợi ý được cache 7 ngày, web chỉ gọi khi người dùng ngừng gõ 0,5 giây và từ 3 ký tự — một lần thêm chi nhánh tốn khoảng 3–10 yêu cầu. Gói Free yêu cầu ghi nguồn: form đã hiện "Powered by Geoapify · © OpenStreetMap contributors".

## Bước 8 — Trợ lý AI: Ollama (Qwen) trên máy bạn + Cloudflare Tunnel (Cấp 7)

> Render free chỉ có 512 MB RAM nên không chạy nổi mô hình ngôn ngữ. Mô hình chạy trên **máy của bạn** (đã chốt: RTX 3060 12 GB, `qwen2.5:7b`), backend trên Render gọi vào qua một đường hầm có khóa. **Máy bạn phải bật và Ollama phải chạy** khi người dùng dùng trợ lý (lúc bảo vệ chỉ cần bật trước giờ demo). Backend vẫn chạy bình thường khi máy tắt — chỉ riêng trợ lý báo "tạm thời không khả dụng".

1. Cài Ollama (<https://ollama.com>), rồi `ollama pull qwen2.5:7b`. Đặt biến môi trường Windows `OLLAMA_KEEP_ALIVE=30m` để mô hình không bị nhả khỏi VRAM sau vài phút (nạp lạnh mất **1–2 phút**; trước giờ demo hãy hỏi thử một câu để “làm nóng”).
2. **Khóa API ở trước Ollama** (Ollama không có xác thực; đường hầm là công khai nên bắt buộc có khóa). Dùng Caddy (<https://caddyserver.com>, cài: `winget install -e --id CaddyServer.Caddy`), file `Caddyfile`:

   ```
   :11435 {
       bind 127.0.0.1
       @unauth not header Authorization "Bearer {env.OLLAMA_PROXY_KEY}"
       respond @unauth 401
       reverse_proxy localhost:11434 {
           header_up Host localhost:11434
           flush_interval -1
       }
   }
   ```

   Đặt `OLLAMA_PROXY_KEY` là một chuỗi ngẫu nhiên dài (vd tạo bằng `openssl rand -hex 24`) rồi chạy `caddy run` trong thư mục chứa file. `header_up Host` là bắt buộc: Ollama trả **403** nếu `Host` là tên miền của đường hầm. `flush_interval -1` để dòng chữ trả về từng đoạn, không bị gom đệm.
3. Mở đường hầm tới cổng của Caddy (**không** trỏ thẳng vào 11434): cài `cloudflared` (`winget install -e --id Cloudflare.cloudflared`), chạy `cloudflared tunnel --url http://127.0.0.1:11435` — lệnh in ra địa chỉ `https://xxxx.trycloudflare.com`. Địa chỉ dạng này **đổi mỗi lần chạy lại**; muốn cố định thì tạo *named tunnel* với một tên miền của bạn (Cloudflare Zero Trust → Tunnels).
4. Render → `flexiwork-api` → **Environment**: thêm
   * `Ollama__BaseUrl` = địa chỉ đường hầm (không có dấu `/` ở cuối),
   * `Ollama__ApiKey` = đúng giá trị `OLLAMA_PROXY_KEY` ở trên.
   Các giá trị khác (`Ollama__Model`, `Ollama__TimeoutSeconds`, `Assistant__*`, `Attrition__*`) đã có mặc định trong `appsettings.json`.
5. Thử: đăng nhập app, mở Trợ lý, hỏi “Em còn mấy ngày phép?”. Câu đầu có thể chậm nếu mô hình chưa được nạp.

> Backend gửi một dòng chú thích `: ping` mỗi 15 giây trong lúc chờ mô hình để Cloudflare (ngắt kết nối im lặng sau ~100 giây) không cắt luồng. Giới hạn: 60 câu/người/ngày (`Assistant__MaxMessagesPerUserPerDay`). Chưa kiểm thử đường hầm với Render thật — kiểm thử ở máy local (API ↔ Ollama trực tiếp) đã đạt.

## Bước 9 — App di động: build APK Android bằng EAS (Task 3.4, 6.3)

**Chạy thử nhanh:** Expo Go là đủ cho phần lớn tính năng — tạo `FW.Frontend/mobile/.env.local` trỏ về Render:
```
EXPO_PUBLIC_API_BASE_URL=https://flexiwork-api.onrender.com/api
EXPO_PUBLIC_HUB_BASE_URL=https://flexiwork-api.onrender.com/hubs
```
**Bản demo cài thẳng lên điện thoại (APK):** đọc Wi-Fi BSSID để chấm công và dùng camera / vị trí đầy đủ cần bản build riêng. Đã kiểm tra sẵn (19/11/2026):
`expo-doctor` 20/20, `npm ci` sạch không xung đột, `expo export --platform android` đóng gói được (Hermes), `expo-font` đã thêm (Ionicons cần nó ngoài Expo Go).
URL API của bản build nằm trong `FW.Frontend/mobile/eas.json` (`preview` và `production`) — sửa nếu Render cấp domain khác.

1. Tạo tài khoản miễn phí tại <https://expo.dev>.
2. Cài công cụ và đăng nhập:
   ```powershell
   npm i -g eas-cli
   eas login
   ```
3. Tạo dự án EAS **một lần** (ghi `extra.eas.projectId` vào `app.json` — không phải bí mật, nên commit):
   ```powershell
   cd FW.Frontend\mobile
   eas init
   ```
4. Build APK (gói free xếp hàng, thường 15–30 phút; lần đầu EAS hỏi tạo keystore → trả lời **Yes**, để EAS quản lý):
   ```powershell
   eas build --profile preview --platform android
   ```
5. Khi xong, EAS in ra link tải; mở link trên điện thoại Android (hoặc quét mã QR), tải APK và cài (cho phép “cài từ nguồn không rõ” cho trình duyệt).
6. **Thử trên máy thật:** Render ngủ sau ~15 phút nên lần đăng nhập đầu có thể mất ~50 giây (UptimeRobot ở Bước 6 giúp tránh). Cấp quyền **Camera**, **Vị trí chính xác** và bật dịch vụ vị trí (Android cần vị trí bật mới đọc được BSSID Wi-Fi). Đi qua: đăng nhập → đổi mật khẩu tạm → đăng ký khuôn mặt → chấm công → tạo đơn → chat có gửi ảnh → thông báo thời gian thực.

### Thông báo đẩy khi app đóng (Task 5.10)
Expo Push chuyển thông báo tới Firebase (FCM). Backend không cần cấu hình thêm biến nào; cần migration `020` và làm **một lần**:

1. <https://console.firebase.google.com> → tạo dự án → thêm app Android với tên gói `vn.flexiwork.mobile` → tải `google-services.json` đặt vào `FW.Frontend/mobile/` (đã chặn trong `.gitignore`).
2. Firebase **Project settings → Service accounts → Generate new private key**; tải file đó lên <https://expo.dev> → dự án → **Project settings → Credentials → Android** → mục **FCM V1 service account key**. File này là bí mật, không để trong thư mục dự án.
3. Đưa `google-services.json` lên EAS để máy build dùng được:
   ```powershell
   cd FW.Frontend\mobile
   eas env:create --name GOOGLE_SERVICES_JSON --type file --value .\google-services.json --visibility secret --environment preview
   ```
   Bản `production` thì chạy lại với `--environment production`. Đổi file Firebase thì dùng `eas env:update`.
4. Build APK mới, cài, đăng nhập và **cho phép thông báo**. Đóng app rồi công bố một lịch từ Web: thông báo hiện trên thanh trạng thái, chạm vào mở màn Lịch ca.

Không nhận được: xem Render → Logs dòng `Không đẩy được … thông báo` (`InvalidCredentials` = khóa FCM ở bước 2 sai hoặc chưa tải lên; lỗi giao có thể tới sau ~15 phút); kiểm tra quyền thông báo và chế độ tiết kiệm pin trên máy. Expo Go và máy không có dịch vụ Google không nhận được. Tin nhắn chat chưa đẩy.

### Cập nhật app qua mạng (EAS Update)
Đã cấu hình (12/12/2026): `expo-updates`, `updates.url` và `runtimeVersion` (`policy: appVersion`) trong `app.json`, kênh `preview` / `production` trong `eas.json`. Chỉ APK build **sau** khi cấu hình mới nhận được cập nhật; APK cũ phải cài lại một lần.

1. **Một lần:** đưa địa chỉ API lên môi trường EAS. Khối `env` trong `eas.json` chỉ dùng khi build, `eas update` không đọc; thiếu bước này thì bản cập nhật lấy giá trị trong `.env.local` (thường là IP máy dev):
   ```powershell
   eas env:create --name EXPO_PUBLIC_API_BASE_URL --value https://flexiwork-api.onrender.com/api --visibility plaintext --environment preview
   eas env:create --name EXPO_PUBLIC_HUB_BASE_URL --value https://flexiwork-api.onrender.com/hubs --visibility plaintext --environment preview
   ```
2. **Mỗi lần sửa mã JS/TS** (màn hình, logic, chữ, ảnh trong `assets`):
   ```powershell
   cd FW.Frontend\mobile
   eas update --channel preview --environment preview --platform android --message "mô tả ngắn"
   ```
   Điện thoại tải bản mới ở lần mở app kế tiếp và áp dụng ở lần mở sau nữa (tắt hẳn app rồi mở lại hai lần).
3. **Vẫn phải build APK mới** khi: thêm / nâng thư viện có mã native (`npx expo install …`, nâng Expo SDK), đổi quyền, plugin hay cấu hình native trong `app.json` / `app.config.js`, đổi `google-services.json`. Khi đó **tăng `version` trong `app.json`** (vd `1.0.0` → `1.0.1`) trước khi build, để bản cập nhật JS mới không bị gửi tới APK cũ không tương thích.

Gói free có giới hạn số lượt build và số người dùng nhận cập nhật mỗi tháng (đủ cho demo).

### Link tải cố định cho người mới (GitHub Releases)
Link luôn trỏ tới APK mới nhất, **không đổi** sau các lần build: <https://github.com/diggory1102/FlexiWork/releases/latest/download/FlexiWork.apk>. Mã QR của link này: `docs/qr-tai-app-android.png` (in một lần là dùng mãi). Bản đầu tiên: release `android-v1.0.0` (12/12/2026).

- Cập nhật JS bằng `eas update`: **không cần làm gì** ở đây, APK trên release tự nhận bản mới khi mở app.
- Build APK mới (đã tăng `version`): tải APK từ link EAS in ra, **giữ đúng tên file `FlexiWork.apk`**, rồi tạo release mới:
  ```powershell
  gh release create android-v1.0.1 .\FlexiWork.apk --target main --title "FlexiWork Android 1.0.1" --notes "Mô tả thay đổi" --latest
  ```
  Đổi tên file thì link cố định hỏng (link trỏ tới tên file trong release mới nhất).

---

## Kiểm tra sau triển khai (không cần mật khẩu)

```powershell
powershell -File FW.Backend\scripts\smoke-prod.ps1
```
Script chỉ ĐỌC (không đăng nhập, không ghi dữ liệu): API còn sống ở chế độ Production, CSDL và Redis trả lời, CORS chỉ nhận đúng domain Web, Swagger đã tắt, API và hai hub SignalR đòi đăng nhập, Web mở được cả đường dẫn con. Có thể truyền `-Api` / `-Web` nếu domain khác. Gặp `[LỖI]` thì dòng đó nói biến môi trường nào cần xem.

Sau mỗi lần push có migration mới, kiểm tra thủ công thêm: đăng nhập Web bằng tài khoản Admin, mở trang dùng cột / bảng mới (Khung ca, Xếp lịch…); lỗi 500 gần như luôn do **chưa chạy migration trên TiDB** hoặc câu SQL dùng cú pháp TiDB không hỗ trợ (đọc dòng `MySqlException` trong Render → Logs).

---

## Khi cập nhật CSDL về sau

Không có migration tự động (theo thiết kế Chương 2). Mỗi thay đổi schema kèm một file `FW.Backend/FW.Infrastructure/Database/migrations/NNN_*.sql` chỉ chứa `ALTER TABLE`/`CREATE TABLE` — chạy file đó lên TiDB giống Bước 1.4, **không** chạy lại `flexiwork_schema.sql`. CSDL tạo mới từ `flexiwork_schema.sql` đã có sẵn mọi thay đổi nên không cần chạy migration.

**Chạy migration *trước* khi `git push`** — code mới trên Render đọc cột mới ngay khi khởi động:

```powershell
$mysql = "C:\Program Files\MySQL\MySQL Server 8.0\bin\mysql.exe"
cd FW.Backend\FW.Infrastructure\Database\migrations
& $mysql --host=<HOST> --port=4000 --user=<USERNAME> -p --ssl-mode=REQUIRED --default-character-set=utf8mb4 -e "source 004_face_profiles_model_buffalo_sc.sql;"   # thay bằng tên file cần chạy
```

**Kiểm tra CSDL đã đủ migration chưa** — script `check_migrations.sql` **chỉ đọc** (không tạo, sửa hay xóa gì), đã thử trên MySQL 8 và TiDB 8.5:

```powershell
$mysql = "C:\Program Files\MySQL\MySQL Server 8.0\bin\mysql.exe"
cd FW.Backend\FW.Infrastructure\Database
& $mysql --host=<HOST> --port=4000 --user=<USERNAME> -p --ssl-mode=REQUIRED --default-character-set=utf8mb4 --table -e "source check_migrations.sql;"
```

Bảng đầu: mỗi migration một dòng. `OK` là đủ; `THIEU` thì cột `muc_thieu` nêu bảng / cột / chỉ mục / khóa ngoại còn thiếu → chạy file migration tương ứng rồi kiểm tra lại. Bảng sau kiểm tra dữ liệu mặc định; riêng `overtime_multiplier` ghi `KHONG CO` vẫn ổn (ứng dụng dùng hệ số 1,5). Thêm migration mới thì bổ sung đối tượng của nó vào danh sách trong script.

| File | Nội dung | TiDB |
|---|---|---|
| `001_users_password_changed_at.sql` | Cột `users.password_changed_at` — đổi mật khẩu thì đăng xuất các thiết bị khác | ✅ |
| `002_shifts_schedules_face_profiles.sql` | Khung ca theo chi nhánh + số phút cho phép đi muộn/về sớm; lịch nháp/công bố; Face ID lưu mã ảnh & tên mô hình | ✅ |
| `003_violation_rules_system_settings.sql` | Quy tắc trừ công / phạt theo bậc + số công chuẩn tháng (kèm giá trị mặc định) | ✅ |
| `004_face_profiles_model_buffalo_sc.sql` | Tên mô hình mặc định của `face_profiles` là `buffalo_sc` | ☐ |
| `005_attendance_logs_three_layer.sql` | Thiết kế lại `attendance_logs` cho chấm công 3 lớp (bảng cũ đổi tên thành `attendance_logs_backup_005`; **chạy lại an toàn** — đã migrate thì tự bỏ qua). Sau đó kiểm tra bảng sao lưu 0 dòng rồi xóa bằng lệnh ở cuối file | ✅ |
| `006_leave_requests_categories.sql` | Đơn từ (Task 4.1): `leave_types` thêm nhóm đơn (nghỉ / đổi ca / OT / giải trình), trừ phép năm, bật/tắt + loại "Giải trình đi muộn / về sớm"; `leave_requests` thêm chi nhánh xử lý, giờ OT, phản hồi đổi ca của đồng nghiệp, lượt chấm công được giải trình; `system_settings.annual_leave_days` = 12. **Chạy lại an toàn.** Mỗi câu ALTER chỉ làm một việc (TiDB không cho một câu vừa thêm cột vừa tham chiếu cột đó). Cuối file in danh sách 6 loại đơn và `6`, `9`, `2` (số cột / khóa ngoại mới) | ✅ |
| `007_leave_balance_adjustments.sql` | Duyệt đơn (Task 4.2): bảng `leave_balance_adjustments` (lịch sử HR cộng / trừ quỹ phép kèm lý do). Trạng thái lịch mới `on_leave` không cần đổi cấu trúc. **Chạy lại an toàn.** Cuối file in `1` | ☐ |
| `008_shift_task_checklists.sql` | Checklist công việc theo ca (Task 4.3): `shift_tasks` thêm chi nhánh, chức vụ, giai đoạn đầu / trong / cuối ca, thứ tự, bắt buộc ảnh; `shift_task_assignments` thêm mã ảnh, thời gian sửa, `UNIQUE(schedule_id, task_id)`. **Chạy lại an toàn**, mỗi câu ALTER một việc. Cuối file in `6`, `2`, `1` | ☐ |
| `009_chat.sql` | Chat nội bộ (Task 5.2): `conversations.unique_key` (UNIQUE — chống tạo trùng phòng), `conversation_members.last_read_message_id` (số tin chưa đọc), `messages.image_public_id` + chỉ mục `(conversation_id, id)`. **Chạy lại an toàn**, mỗi câu ALTER một việc. Cuối file in `3`, `2` | ☐ |
| `010_monthly_timesheets.sql` | Bảng công tháng (Task 5.3): bảng `monthly_timesheets` cũ (chưa có dữ liệu) đổi tên thành `monthly_timesheets_backup_010` rồi tạo bảng mới (số ca, ngày công, giờ OT, vi phạm, nghỉ có / không lương, trạng thái nháp → xác nhận → khóa). **Chạy lại an toàn** — đã migrate thì tự bỏ qua. Cuối file in `1`, `0`, `1` (cột mới, số dòng, còn bảng sao lưu); sau đó kiểm tra bảng sao lưu 0 dòng rồi xóa bằng lệnh ở cuối file | ☐ |
| `011_payroll_config.sql` | Cấu hình lương (Task 5.4): `users.base_salary`, `users.hourly_rate`; bảng `allowances`, `user_allowances`, `payroll_periods`, `payslips`, `payslip_items`; 3 phụ cấp mẫu + hệ số OT 1,5 (chỉ thêm khi chưa có). **Chạy lại an toàn**, mỗi câu ALTER một việc. Cuối file in `2`, `5`, `3`, `1`. Bảng kỳ lương / phiếu lương của Task 5.5 cũng tạo ở file này — Task 5.5 không có migration riêng | ☐ |
| `012_chat_groups.sql` | Nhóm chat tùy chỉnh (UC 7.2): cột `conversations.created_by` (người tạo = quản trị nhóm; NULL với chat 1-1 và nhóm chi nhánh). **Chạy lại an toàn** | ☐ |
| `013_attendance_checkout_adjust.sql` | Điều chỉnh giờ ra thủ công (Task 6.1): `attendance_logs.checkout_adjusted_by`, `checkout_adjusted_at`, `checkout_adjust_note`. **Chạy lại an toàn** | ☐ |
| `014_shift_staffing.sql` | Định biên ca (Task 6.6): `shifts.min_staff` (cảnh báo khi thiếu người) và `shifts.max_staff` (chặn khi đủ người); hai cột NULL = không giới hạn nên ca cũ không đổi. **Chạy lại an toàn** | ☐ |
| `015_shift_staffing_rules.sql` | Ngoại lệ định biên ca (Task 6.6, bước 2): bảng `shift_staffing_rules` (ghi đè số người tối thiểu / tối đa của ca cho một ngày hoặc một thứ trong tuần, theo chi nhánh). Không có dòng nào thì mọi ca giữ định biên mặc định. **Chạy lại an toàn** | ☐ |
| `016_shift_task_assign_mode.sql` | Cách giao việc trong ca (Task 4.3, bổ sung): `shift_tasks.assign_mode` (`each` mỗi người một bản — mặc định, như trước; `shared` làm chung, một người xong là cả ca xong) và `shift_task_assignments.completed_by` (người đã bấm hoàn thành). Việc cũ giữ `each` nên không đổi hành vi. **Chạy lại an toàn** | ☐ |
| `017_attendance_attempts.sql` | Nhật ký mọi lượt bấm chấm công, kể cả bị từ chối (Task 6.5): bảng mới `attendance_attempts` (lớp chặn, khoảng cách GPS, điểm khuôn mặt, trạng thái Wi-Fi, thời gian xử lý). Chỉ tạo bảng mới, không đụng bảng cũ; chưa chạy thì chấm công vẫn bình thường nhưng không có số liệu thí nghiệm. **Chạy lại an toàn** | ☐ |
| `018_ai_assistant_attrition.sql` | Trợ lý AI + cảnh báo nghỉ việc (Cấp 7): 4 bảng mới `assistant_conversations`, `assistant_messages` (hội thoại), `assistant_drafts` (bản nháp đơn chờ xác nhận), `attrition_risk_snapshots` (điểm nguy cơ theo tuần). Chỉ tạo bảng mới, không đụng bảng cũ; chưa chạy thì mọi chức năng khác vẫn bình thường nhưng trợ lý và cảnh báo sẽ báo lỗi. **Chạy lại an toàn** | ☐ |
| `019_availability_position_staffing.sql` | Tự phân ca, bước 1 (Task 6.7): 4 bảng mới `availability_weeks`, `availability_slots` (lịch rảnh theo tuần), `shift_position_requirements` (định biên theo vị trí), `user_secondary_positions` (chức vụ kiêm nhiệm); cột `schedules.position_id` (vị trí đứng trong ca, NULL = chức vụ chính); 5 cài đặt hạn đăng ký và giới hạn phân ca (chỉ thêm khi chưa có). **Bắt buộc chạy trước khi push** — chưa chạy thì xếp lịch, chấm công, checklist và đổi ca đều lỗi 500 vì thiếu cột `schedules.position_id`. **Chạy lại an toàn.** Cuối file in `4`, `1`, `5` | ☐ |
| `020_user_push_tokens.sql` | Thông báo đẩy khi ứng dụng đóng (Task 5.10): bảng mới `user_push_tokens` (mã Expo Push của từng điện thoại, gắn với phiên đăng nhập). **Bắt buộc chạy trước khi push** — chưa chạy thì đăng ký mã thiết bị lỗi 500. **Chạy lại an toàn.** Cuối file in `1` | ☐ |

## Xử lý sự cố

| Triệu chứng | Nguyên nhân thường gặp |
|---|---|
| Web báo "Không thể kết nối tới máy chủ" | Backend đang ngủ (chờ 1 phút) hoặc sai `VITE_API_BASE_URL` (phải kết thúc bằng `/api`) |
| Trình duyệt báo lỗi CORS | `Cors__AllowedOrigins__0` chưa đúng domain Vercel (không có `/` ở cuối). Để trống thì API không cho domain nào gọi từ trình duyệt và ghi cảnh báo trong Render → Logs |
| Render Logs: `Chưa cấu hình gửi email` | Thiếu `Brevo__ApiKey` |
| Render Logs: lỗi kết nối MySQL | Thiếu `SslMode=Required`, sai cổng (TiDB là `4000`), hoặc username thiếu phần tiền tố `xxxxxxxx.root` |
| Không tạo được Admin đầu tiên | Mật khẩu Bootstrap không đạt quy tắc, hoặc chưa chạy `flexiwork_seed_production.sql` (thiếu bảng vai trò) |
| Email không tới | Email người gửi chưa được xác minh trên Brevo; kiểm tra thư mục Spam |
| Render Logs: `Chưa có mô hình nhận diện khuôn mặt` | Build Docker không tải được mô hình (mạng / sai mã băm) — Manual Deploy lại; chạy trên máy thì chạy `scripts/download-face-models.ps1` |
| Đăng ký Face ID báo "Ảnh có nhiều khuôn mặt" / "Khuôn mặt quá nhỏ" | Chụp một mình, chính diện, đưa điện thoại lại gần |
