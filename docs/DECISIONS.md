# NetworkDownloadTray — Nhật ký quyết định

Ghi các quyết định không hiển nhiên: **gì**, **vì sao**, **cách đảo ngược**. Mục mới thêm vào cuối, mã `D<số>`,
cùng một định dạng tiêu đề. Khi hai nhánh trùng mã, nhánh merge sau đổi sang mã trống kế tiếp.
Số đo và chi tiết tối ưu hoá nằm ở `OPTIMIZATION_PLAN.md`; lịch sử từng bước ở `IMPLEMENTATION_HISTORY.md`.

## D1 — Không đóng rồi tạo lại `MainWindow` sau khi ẩn (2026-09-23)

- **Gì:** cửa sổ chỉ ẩn xuống khay, không `Close()` rồi tạo mới khi mở lại.
- **Vì sao:** đã đo: sau `Close` thật và GC, private bytes vẫn ~47 MB vì các kiểu WPF đã nạp không được trả lại.
  Thu gọn working set bằng `MemoryTrimScheduler` đạt mục tiêu mà không phải dựng lại cửa sổ.
- **Đảo ngược:** chỉ khi có số đo mới cho thấy lợi ích; xem `OPTIMIZATION_PLAN.md`.

## D2 — Giữ chu kỳ lấy mẫu 1 giây, không bật `InvariantGlobalization`, EfficiencyMode, cache `TrayIconSize.Read()` (2026-09-23)

- **Gì:** bốn đề xuất tối ưu bị loại có chủ đích.
- **Vì sao:** `TrayIconSize.Read()` chỉ tốn ~2 µs nên cache không đáng; ba đề xuất còn lại đã được xét và loại
  trong `OPTIMIZATION_PLAN.md` (lý do chi tiết ở đó).
- **Đảo ngược:** đề xuất lại kèm số đo mới (không đề xuất lại khi chưa có dữ liệu).

## D3 — Tạm dừng (suspend) chỉ reset, không dừng timer

- **Gì:** khi hệ thống ngủ, `DownloadMonitorService` reset baseline nhưng timer vẫn chạy; chỉ khoá/ngắt phiên mới tạm dừng timer.
- **Vì sao:** `SystemEvents` không báo `PBT_APMRESUMEAUTOMATIC`, nên timer đã dừng có thể không bao giờ chạy lại.
- **Đảo ngược:** chỉ khi có tín hiệu resume đáng tin cậy.

## D4 — Mục khởi động HKCU Run dùng chung giữa các bản; chỉ xoá khi trỏ đúng EXE này (2026-12-04, #13)

- **Gì:** `IsEnabled()` đúng chỉ khi giá trị Run trỏ tới EXE này; `SetEnabled(false)` chỉ xoá khi đó.
- **Vì sao:** các bản khác (ví dụ bản Rust) dùng chung giá trị; tắt ở bản này không được xoá mục của bản kia.
- **Đảo ngược:** đổi tên giá trị Run riêng cho mỗi bản (cần quyết định chung giữa các bản; còn mở).

## D5 — CI bỏ build Windows khi PR chỉ đổi tài liệu, bằng `if` ở cấp job (2026-12-05, #17)

- **Gì:** job `changes` (ubuntu) tính `code=false` nếu mọi file đổi là `*.md`, `LICENSE` hoặc `.github/dependabot.yml`; `build-test` bị bỏ qua bằng `if`.
- **Vì sao:** job bị bỏ qua vẫn thoả check bắt buộc `build-test`; bộ lọc `paths` ở cấp workflow sẽ làm check chờ mãi.
- **Đảo ngược:** xoá job `changes` và điều kiện `if` trong `.github/workflows/ci.yml`.

## D6 — WPF render bằng phần mềm; tắt TieredPGO và EventSource; bản portable ReadyToRun x64 (2026-12-28)

- **Gì:** `RenderOptions.ProcessRenderMode = SoftwareOnly` trong `OnStartup`; `TieredPGO=false`, `EventSourceSupport=false`; `portable.pubxml` thêm `RuntimeIdentifier=win-x64` và `PublishReadyToRun`.
- **Vì sao:** cửa sổ chỉ là một bảng nhỏ, không cần GPU: private bytes khi cửa sổ mở giảm từ khoảng 55–60 MB xuống 34–36 MB (harness trong tiến trình, 7 lần mỗi chế độ), CPU không khác biệt rõ. ReadyToRun: số method phải JIT lúc chạy từ 121 xuống 37. TieredPGO/EventSource: theo phân tích, chưa đo riêng.
- **Đánh đổi:** bản portable chỉ chạy trên Windows x64; `dotnet-counters`/EventListener không còn dùng được.
- **Đảo ngược:** bỏ từng dòng tương ứng.
