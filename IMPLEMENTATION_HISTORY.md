# NetworkDownloadTray — Implementation History

File này ghi lại tuần tự mọi thay đổi theo `PLAN.md`.

## 2026-09-12 — Khởi tạo kế hoạch

- Tạo `PLAN.md`.
- Tạo `IMPLEMENTATION_HISTORY.md`.
- Xác định ưu tiên P0:
  - Lifetime của icon tạo từ `Icon.FromHandle`.
  - Lifecycle `OnClosing` và `Application.Shutdown`.
  - Ghi ICO tạm mỗi giây.
- Chưa đánh dấu bước code nào hoàn thành.
- Ghi chú môi trường: cần kiểm tra khả năng build/test bằng .NET SDK trước khi kết luận.

### 2026-09-12 — P0.1 — Sửa lifetime tray icon

- Mục tiêu: không trả về `Icon` còn phụ thuộc vào handle của `Bitmap` sắp bị dispose.
- File thay đổi: `Services/TrayIconRenderer.cs`.
- Thay đổi chính: tạo icon tạm từ handle, clone icon, sau đó dispose icon tạm an toàn.
- Kiểm tra đã chạy: kiểm tra tĩnh source; chưa build vì môi trường hiện chưa có `dotnet` CLI.
- Kết quả: đã loại bỏ lỗi lifetime rõ ràng trong `Icon.FromHandle`.
- Vấn đề còn lại: pipeline ICO/ImageSource và alpha cần được kiểm tra khi build/runtime thật.
- Bước tiếp theo: P0.2 — sửa lifecycle đóng cửa sổ và Exit.

### 2026-09-12 — P0.2 — Sửa lifecycle đóng cửa sổ và Exit

- Mục tiêu: phân biệt rõ `Hide to tray` với shutdown thật.
- Files thay đổi: `App.xaml.cs`, `MainWindow.xaml.cs`, `Services/DownloadMonitorService.cs`.
- Thay đổi chính: thêm `App.IsExiting` và `ShutdownApplication()`. Nút Exit và menu tray dùng shutdown tập trung; nút X chỉ ẩn cửa sổ. Event được unsubscribe chỉ khi cửa sổ thực sự đóng.
- Kiểm tra đã chạy: kiểm tra tĩnh source; chưa build vì môi trường chưa có `dotnet` CLI.
- Kết quả: loại bỏ logic `OnClosing` luôn hủy shutdown.
- Vấn đề còn lại: cần kiểm tra runtime bằng Visual Studio để xác nhận menu Exit kết thúc process.
- Bước tiếp theo: P0.3 — loại bỏ I/O ICO lặp lại mỗi giây hoặc cache icon an toàn.

### 2026-09-12 — P0.3 — Cache tray icon theo giá trị hiển thị

- Mục tiêu: tránh render bitmap và ghi file ICO mỗi giây khi số hiển thị không đổi.
- File thay đổi: `Services/DownloadMonitorService.cs`.
- Thay đổi chính: lưu `_lastIconKey` và `_lastIconSource`; chỉ tạo `Icon`/`BitmapImage` khi chuỗi tray thay đổi.
- Kiểm tra đã chạy: kiểm tra tĩnh source; chưa build vì môi trường chưa có `dotnet` CLI.
- Kết quả: giảm I/O và giảm số lần tạo GDI/WPF image trong các tick ổn định.
- Vấn đề còn lại: cần kiểm tra alpha/lifetime thực tế trong Visual Studio; bước P0.1 đã clone icon handle trước dispose bitmap.
- Bước tiếp theo: P1.1 — gộp việc đọc adapter và diagnostics trong một lần lấy mẫu.

### 2026-09-12 — P1.1 — Gộp network sample và diagnostics

- Mục tiêu: không enumerate network adapter hai lần trong cùng một tick.
- Files thay đổi: `Models/NetworkReadResult.cs`, `Services/NetworkSpeedReader.cs`, `Services/DownloadMonitorService.cs`.
- Thay đổi chính: thêm `ReadWithDiagnostics()`, đọc adapter/statistics một lần rồi trả về cả `DownloadSpeedSnapshot` và diagnostics.
- Kiểm tra đã chạy: kiểm tra tĩnh source; chưa build vì môi trường chưa có `dotnet` CLI.
- Kết quả: giảm số lần gọi network API trong mỗi chu kỳ.
- Vấn đề còn lại: giữ `Read()`/`GetDiagnostics()` cũ để tương thích nội bộ; cần xóa hoặc chuyển thành wrapper sau khi test mới ổn định.
- Bước tiếp theo: P1.2 — giảm refresh toàn bộ DataGrid mỗi giây.

### 2026-09-12 — P1.2 — Giảm refresh DataGrid

- Mục tiêu: tránh reset toàn bộ bảng adapter mỗi giây.
- File thay đổi: `MainWindow.xaml.cs`.
- Thay đổi chính: giới hạn cập nhật `AdapterGrid.ItemsSource` tối đa một lần mỗi 5 giây; tốc độ vẫn cập nhật mỗi giây.
- Kiểm tra đã chạy: kiểm tra tĩnh source; chưa build vì môi trường chưa có `dotnet` CLI.
- Kết quả: giảm nhấp nháy và giảm chi phí refresh UI.
- Vấn đề còn lại: bước sau có thể chuyển sang `ObservableCollection` để cập nhật từng dòng nếu cần realtime đầy đủ.
- Bước tiếp theo: P1.3 — cải thiện adapter filtering và lưu override theo interface Id.

## 2026-09-12 — Tiếp tục P1.3 / P1.4 và kiểm chứng tự động

- Môi trường hiện có .NET SDK 10.0.400. Đặt DOTNET_CLI_HOME trong work/dotnet-home để chạy trong sandbox.
- P1.3: tách AdapterFilter, lưu AdapterOverrides theo interface ID. Chọn dòng trong bảng rồi mở menu Include / Exclude / Automatic. Override không ép adapter Down thành Up; thiếu statistics vẫn bị loại.
- Tách AdapterCounterTracker; tính delta riêng mỗi ID. Adapter mới chỉ tạo baseline, counter giảm bị bỏ qua, khoảng đo trên 10 giây reset baseline. Xóa các hàm reader cũ trùng logic.
- P1.4: SettingsService nhận đường dẫn tùy chọn cho test, lưu file tạm cùng thư mục rồi move thay thế, dọn file tạm; load chịu JSON lỗi/null/thiếu quyền. UI báo lỗi lưu thay vì crash. Chặn checkbox tự ghi settings trong lúc khởi tạo.
- Sửa làm tròn midpoint theo AwayFromZero, chống NaN/Infinity.
- Hiệu chỉnh kết luận P0.1 cũ: GetHicon tạo handle độc lập, không phải handle phụ thuộc lifetime Bitmap. Clone đơn thuần chưa giải phóng native handle ban đầu; đã thêm DestroyIcon trong finally. Chưa tuyên bố giải quyết alpha đen hoặc stress-test GDI.
- Bảng giữ selected ID khi refresh, không refresh lúc menu đang mở hoặc cửa sổ ẩn.
- Build/test: dotnet test NetworkDownloadTray.sln --no-restore thành công sau thay đổi cuối; 12 passed, 0 failed, 0 skipped. Chưa kiểm tra trực quan tray/menu và đăng nhập Windows trong phiên này.
- Còn lại: P1.5 kiểm tra system events/Explorer, P1.6 tách tray service, P1.7 mở rộng test renderer/startup, các bước P2. P0.3 vẫn còn file ICO khi giá trị thay đổi, chưa phải pipeline memory-only.

## 2026-09-12 — Hoàn thiện các bước còn lại (kết quả mới nhất)

### P1.5 — System events và recovery

- DownloadMonitorService đăng ký PowerModeChanged khi Start, bỏ đăng ký khi Dispose. Reset generation/baseline để kết quả trước resume hoặc đổi cấu hình không được công bố sau đó.
- Mỗi adapter giữ counter riêng; mất kết nối/counter reset/đọc lỗi không được tính thành lưu lượng mới.
- H.NotifyIcon 2.4.1 đã có TaskbarCreated handler. TrayIconService bổ sung retry khi IsCreated=false, cách tối thiểu 5 giây.
- App xử lý SessionEnding, giữ cửa sổ hiện nếu chưa đăng ký được tray; chặn chạy trùng bằng mutex theo Windows session.
- Chưa sleep/restart Explorer/đăng xuất thật. Native tray test trong sandbox trả TryCreate failed; đây là kiểm tra chưa qua, không phải chứng cứ lỗi renderer.

### P1.6 — Service boundaries

- Tách INetworkStatisticsProvider/NetworkStatisticsProvider, reader thuần logic có clock inject, monitor background không phụ thuộc tray, ITrayIconService/TrayIconService.
- Tách IStartupStore/RegistryStartupStore, WindowsStartupService chỉ kiểm tra/lưu command hợp lệ.
- MainWindow nhận service qua constructor. App chịu composition/lifecycle.
- Đọc thống kê IP chung; lấy adapter/statistics một lần mỗi sample.
- Timer không chồng lần đọc; chạy sampling trên Task.Run, trả snapshot về dispatcher, không công bố sau Dispose.

### P1.7 — Verification

- Tests mới: reader gọi provider một lần, virtual duplicate, read failure, override, alpha/mask từng pixel tại 16/20/24/32/48/64px, 4 digits, handle sau 2.000 icon, startup path quoting/invalid path, WPF hide/reopen/resume/exit, atomic settings.
- Smoke WPF dùng fake tray/store để không sửa Registry và không phụ thuộc Shell. Render screenshot ở work/test-artifacts/window-smoke.png; đã xem ảnh.
- Smoke đã bắt lỗi DataGridCheckBoxColumn TwoWay lên Included readonly; sửa Mode=OneWay và chạy lại thành công.
- NativeTrayTests là opt-in bằng NDT_DESKTOP_TESTS=1; gửi TaskbarCreated chỉ tới HWND của app test, không broadcast hay kill Explorer.

### P2.1 — Pixel renderer và I/O

- Giữ glyph custom 16x16, màu vàng. 4 chữ số dùng bộ 3x7; >9999 giới hạn trên icon, tooltip/cửa sổ vẫn là Mbps đầy đủ.
- Lấy kích thước small icon theo DPI của primary taskbar. Vẽ pixel trực tiếp, chỉ alpha 0/255.
- Encode ICO 32bpp + AND mask thủ công trong memory. Bỏ Bitmap.GetHicon, ICO file, BitmapImage/URI.
- TaskbarIcon.Icon là API được XML/source phiên bản 2.4.1 xác nhận. OnIconChanged dispose icon trước; service chuyển ownership cho thư viện và không dispose icon đang dùng.
- Kiểm tra không tăng GDI/USER handles vượt ngưỡng trong 2.000 lần tạo/hủy; kiểm tra decode góc alpha=0 thành công.

### P2.2 — UI/settings

- ObservableCollection/AdapterRow giữ đối tượng dòng; chỉ refresh membership khi Include thay đổi. Không refresh bảng khi cửa sổ ẩn/menu đang mở.
- Thêm filter All/Included/Excluded, Refresh, Copy selected, Mode và ID; chuột phải chọn đúng dòng.
- Settings có Show adapter diagnostics, đường dẫn startup thật. Không tự ghi Registry mỗi lần mở app; checkbox Startup là đăng ký Run entry, không khẳng định Task Manager chưa disable.
- Tách settings và actions thành hàng riêng, style DataGrid dark, XAML đã format dễ bảo trì.
- Save settings dùng file tạm cùng thư mục, flush-to-disk, move/replace; bắt lỗi và khôi phục lựa chọn UI nếu lưu thất bại.

### P2.3 — Build/publish

- Tạo win-x64.pubxml self-contained single-file không trim và portable.pubxml framework-dependent.
- Portable publish thành công ở outputs/portable. Cần .NET Desktop Runtime 10 x64, giữ nguyên các DLL bên cạnh EXE.
- Self-contained thử restore/publish thất bại do TLS NU1301/SEC_E_NO_CREDENTIALS. Đã xin network/cache permission, thử lại dotnet/curl và Node HTTPS nhưng không tải được. Không thay đổi xác minh TLS hay giả lập runtime pack.
- Chưa có EXE self-contained đã xác minh. Ghi gate này mở trong PLAN.md.
- Giữ profile FolderProfile sẵn có. Bảo toàn VisualStudio .gitignore; bổ sung work/outputs và chỉ whitelist hai profile không chứa bí mật.

### P2.4 — Documentation

- README, RELEASE_CHECKLIST và hướng dẫn trong outputs/portable mô tả thao tác, giới hạn icon, cấu hình, tests, publish và uninstall.
- Không tạo installer/đăng ký startup thật trong phiên kiểm tra.
- Kết quả test cuối và bản đóng gói được bổ sung sau bước verification cuối.

## Template cập nhật mỗi bước

### [Ngày] — [Mã bước] — [Tên bước]

- Mục tiêu:
- Files thay đổi:
- Thay đổi chính:
- Kiểm tra đã chạy:
- Kết quả:
- Vấn đề còn lại:
- Bước tiếp theo:

## 2026-09-12 — Final optimization audit

- Phạm vi: rà toàn bộ code theo PLAN.md, kiểm tra các đường network sampling, tray icon, WPF lifecycle, settings/startup, tests và publish artifacts.
- Kiểm tra: `dotnet test NetworkDownloadTray.sln -c Release --no-restore` và `dotnet build NetworkDownloadTray.sln -c Release --no-restore`.
- Kết quả: 33 tests passed, 0 failed, 1 skipped có chủ đích; build Release 0 warning / 0 error.
- Static review: không còn `Bitmap.GetHicon`, ICO file tạm, enumerate adapter trùng trong một sample, hoặc refresh DataGrid toàn bộ theo từng tick. Renderer alpha/mask và cache theo text + DPI vẫn đúng thiết kế.
- Kết luận: code đã đạt các mục tối ưu bắt buộc trong plan. Còn lại chỉ là release gates cần xác nhận trên Windows desktop thật: native tray, Explorer restart, sleep/resume, startup login, DPI đa màn hình và self-contained publish khi môi trường NuGet/TLS hoạt động.

## 2026-09-23 — R2 — Tối ưu hiệu năng vòng 2 (multi-agent)

- Mục tiêu: giảm chi phí mỗi tick 1 giây (CPU, allocation, wake-up) và bộ nhớ thường trú, không đổi hành vi người dùng. Chi tiết kế hoạch, số đo và phân công agent trong `OPTIMIZATION_PLAN.md`.
- Files thay đổi: `Services/NetworkStatisticsProvider.cs`, `Services/Native/IpHelperApi.cs` (mới), `Services/NetworkSpeedReader.cs`, `Services/AdapterCounterTracker.cs`, `Services/DownloadMonitorService.cs`, `Services/TrayIconRenderer.cs`, `Services/TrayIconService.cs`, `Services/SettingsService.cs`, `App.xaml.cs`, `Models/AdapterRow.cs`, `NetworkDownloadTray.csproj`, `Properties/PublishProfiles/win-x64.pubxml`, tests (`ProviderTests`, `MonitorTests`, `AdapterRowTests` mới; mở rộng `AdapterTests`, `ReaderTests`, `RendererTests`, `DesktopIntegrationTests`).
- Thay đổi chính:
  - Provider lai: danh sách adapter từ `GetAllNetworkInterfaces()` được cache (làm mới khi NetworkChange, sau 30 s, hoặc khi mất GUID); trạng thái và InOctets lấy bằng một lần `GetIfTable2` mỗi tick, ghép theo Guid; fallback về đường managed khi native lỗi. Id adapter giữ nguyên `NetworkInterface.Id`.
  - Tracker double-buffer, 0 byte/tick. Reader đọc provider ngoài phạm vi UI thread chờ; `ConfigureAdapters`/`Reset` không khóa, mẫu đang đọc dở bị bỏ để tránh spike.
  - Tạm dừng lấy mẫu khi khóa phiên, tiếp tục khi mở khóa. Suspend chỉ reset (xem bên dưới).
  - Icon: bỏ `Clone()`, encode ICO vào một `byte[]` (golden hash bảo đảm giống từng byte); tooltip chỉ gửi khi đổi.
  - Cửa sổ chính tạo lười khi khởi động thu nhỏ; `AdapterRow` chỉ notify thuộc tính thay đổi; `JsonSerializerOptions` static.
  - Build: `ConcurrentGarbageCollection=false`, `SatelliteResourceLanguages=en`, `TieredPGO`; win-x64 bật ReadyToRun.
- Kiểm tra đã chạy: `dotnet build -c Release` (0 warning / 0 error); `dotnet test -c Release` (59 passed, 0 failed, 1 skipped có chủ đích); harness so sánh baseline 7dc41c6 và bản mới trên cùng máy.
- Kết quả: CPU mỗi tick 15.6–17.6 ms → ~0.9–1.0 ms; allocation 111 KB → 11 KB; tạo icon 32 px 0.95–1.34 ms → 0.45–0.61 ms; khởi động thu nhỏ bớt ~26 MB private bytes.
- Review độc lập: sửa lỗi MED — dừng timer khi Suspend có thể khiến app ngừng cập nhật mãi mãi vì `SystemEvents` không báo `PBT_APMRESUMEAUTOMATIC`; nay Suspend chỉ reset. Sửa LOW — cache adapter chỉ đánh dấu mới sau khi enumerate thành công.
- Vấn đề còn lại: trạng thái adapter không có dòng `GetIfTable2` (không gặp trên máy này) có thể trễ tới 30 s; win-x64 lớn hơn 16 MB do ReadyToRun; lần Open đầu sau khởi động thu nhỏ mất ~1–2 s.
- Bước tiếp theo: kiểm tra trên desktop thật — native tray test (`NDT_DESKTOP_TESTS=1`), restart Explorer, khóa/mở khóa, sleep/wake.

## 2026-11-29 — R3 — Tối ưu steady-state vòng 3 (multi-agent)

- Mục tiêu: bỏ chi phí quét lại adapter định kỳ và giảm cấp phát mỗi tick; thêm lưới an toàn. Chi tiết trong `OPTIMIZATION_PLAN.md` §9.
- Files thay đổi: `Services/NetworkStatisticsProvider.cs`, `Services/Native/IpHelperApi.cs`, `Services/NetworkSpeedReader.cs`, `Services/AdapterFilter.cs`, `Services/SettingsService.cs`, `.github/workflows/ci.yml` (mới), tests (`ProviderTests`, `SettingsServiceTests` mở rộng; `AllocationBudgetTests` mới), `AGENTS.md` (bảng ngân sách).
- Thay đổi chính: chữ ký tập GUID thay quét 30 s; cache quyết định filter theo Id + tái dùng record; sao lưu settings hỏng; CI.
- Kiểm tra đã chạy: `dotnet build -c Release` (0 warning / 0 error); `dotnet test -c Release` hai lần (75 passed, 0 failed, 1 skipped có chủ đích); harness ngoài repo trên máy thật.
- Kết quả: cấp phát mỗi tick 11.3 KB → 3.1 KB; `AdapterFilter` 5 KB → 40 B cho 36 adapter; số lần quét lại adapter trong 5 phút mô phỏng: ~10 → 1–3.
- Vấn đề còn lại: đổi tên adapter (cùng GUID) chỉ được nhận qua `NetworkChange` hoặc sau tối đa 10 phút; CI cần chạy lần đầu để xác nhận `-warnaserror`; đợt 2 và 3 chưa làm; kiểm tra desktop thật vẫn mở.
- Bước tiếp theo: xử lý kết quả review độc lập, rồi tạo PR khi người dùng yêu cầu.

## 2026-11-29 — R3b — Đường nhanh GetIfEntry2 cho adapter đang tính (multi-agent)

- Mục tiêu: bỏ đọc cả bảng `GetIfTable2` mỗi giây khi chỉ 1–3 adapter feed tốc độ. Chi tiết `OPTIMIZATION_PLAN.md` §9, quy tắc trong `AGENTS.md` (Hot-adapter fast path).
- Files thay đổi: `Services/NetworkStatisticsProvider.cs`, `Services/Native/IpHelperApi.cs`, `Services/NetworkSpeedReader.cs`, `Services/IHotAdapterProvider.cs` (mới), `tests/.../FastPathTests.cs` (mới), `AGENTS.md`, tài liệu plan/history.
- Thay đổi chính: provider chỉ poll `GetIfEntry2` theo Luid cho adapter được tính (≤ 8), đọc đủ bảng mỗi 5 s / khi `NetworkChange` / khi đổi tập / khi bất thường (lỗi, status khác Up, bộ đếm lùi, Guid không khớp). Reader báo tập adapter và, khi thêm adapter trên lần đọc không đầy đủ, đọc lại ngay (đầy đủ) để tick đó làm baseline, không tạo spike.
- Review độc lập (2 góc nhìn): không HIGH; đã sửa test phụ thuộc máy/NetworkChange (seam `Generation`, `EntryReader`), phủ từng nhánh bất thường, kiểm tra Guid trên đường nhanh, tránh hai tick "Measuring" liên tiếp.
- Kiểm tra đã chạy: `dotnet build -c Release -warnaserror` 0 warning; `dotnet test -c Release` hai lần 90 passed, 0 failed, 1 skipped có chủ đích; harness ngoài repo.
- Kết quả: tick 0.5–0.65 ms → ~0.08–0.15 ms (wall), 3.1 KB → 0.86 KB; lần đọc đầy đủ mỗi 5 s vẫn ~0.65 ms.
- Vấn đề còn lại: adapter mới Up không kèm `NetworkChange` và dữ liệu chẩn đoán của adapter không được tính có thể trễ tới 5 s; test provider thật bỏ qua (return) trên máy không có adapter Up có hàng native; chưa chạy app thật.
- Bước tiếp theo: đợt 3 (bộ nhớ `MainWindow`, cần chạy app thật).

## 2026-11-29 — R3c — Trim bộ nhớ khi chỉ còn ở tray

- Mục tiêu: giảm bộ nhớ hiển thị khi app chỉ nằm ở tray. Số đo và quyết định trong `OPTIMIZATION_PLAN.md` (Đợt 3).
- Files thay đổi: `Services/MemoryTrimmer.cs` (mới), `App.xaml.cs`, `MainWindow.xaml.cs`, `tests/.../MemoryTrimTests.cs` (mới), `AGENTS.md`, tài liệu plan/history; `AGENTS.md` cũng bỏ quy tắc "không chạy app thật".
- Thay đổi chính: `MemoryTrimScheduler` (debounce 5 s) gọi GC nén + `SetProcessWorkingSetSize(-1,-1)` sau khởi động thu nhỏ và sau mỗi lần ẩn cửa sổ; hiện cửa sổ/Exit hủy lịch.
- Kiểm tra đã chạy: `dotnet build -c Release -warnaserror` 0 warning; `dotnet test -c Release` hai lần 93 passed, 0 failed, 1 skipped có chủ đích; harness với `App` thật: ẩn → working set 101 MB → 8,6 MB sau 5 s.
- Kết quả: working set khi ẩn ~101 MB → ~8,6 MB; private bytes không đổi (~46 MB). Đóng/tạo lại cửa sổ bị loại vì không giảm private.
- Vấn đề còn lại: các trang bị trim sẽ nạp lại (soft fault) khi mở cửa sổ/tick tiếp theo; chưa kiểm tra trên desktop thật (tray thật, DPI, sleep/wake).

## 2026-12-02 — R3d — Sửa biên 5 s của đường nhanh (PR #4) và bản Rust đầy đủ

- Mục tiêu: xử lý kết quả review Codex và ghi lại việc port sang Rust.
- Files thay đổi: `Services/NetworkStatisticsProvider.cs`, `tests/.../FastPathTests.cs`; tài liệu history.
- Thay đổi chính: `CanReadFast` dùng `<` thay `<=` nên lần đọc đầy đủ diễn ra đúng tại 5 s (trước đó có thể trễ tới 6 s với tick 1 s); thêm test `FullReadHappensExactlyAtTheInterval`.
- Kiểm tra đã chạy: `dotnet build -c Release` 0 warning; `dotnet test -c Release` 94 passed, 0 failed, 1 skipped có chủ đích; CI xanh, PR #4 đã merge.
- Bản Rust: repo riêng `ConanKLOP2/NetworkDownloadTray-rs` (settings.json dùng chung định dạng, tự khởi động, override adapter, cửa sổ chẩn đoán Win32, khóa phiên/suspend, đường nhanh `GetIfEntry2`; 76 test). Máy dev đang chạy bản Rust; chưa có bản thay thế chính thức cho .NET.
- Vấn đề còn lại: kiểm tra desktop thật (icon, DPI, sleep/wake, Explorer khởi động lại) vẫn mở cho cả hai bản; số đo Rust bản đầy đủ chưa so lại được với .NET do có bản .NET khác giữ mutex.
- Bước tiếp theo: chạy `RELEASE_CHECKLIST.md` trên desktop thật.

## 2026-12-03 — R4 — Hardening bảo mật và cửa sổ thu nhỏ

- Mục tiêu: sửa các phát hiện đã kiểm chứng từ đợt đánh giá bảo mật và tối ưu.
- Files thay đổi: `Services/SettingsService.cs`, `Services/AppLog.cs`, `Services/Native/IpHelperApi.cs`, `MainWindow.xaml.cs`, `.github/workflows/ci.yml`, `.github/dependabot.yml` (mới), tests (`SettingsServiceTests`, `DesktopIntegrationTests` mở rộng; `AppLogTests` mới), `AGENTS.md`, `RELEASE_CHECKLIST.md`.
- Thay đổi chính: đọc settings thất bại thì từ chối ghi đè cho tới khi đọc lại được (khởi động lại app); log giới hạn 5 s theo từng operation, test ghi log vào thư mục tạm; mọi P/Invoke của app chỉ tìm DLL trong System32; cửa sổ thu nhỏ ngừng cập nhật UI và được trim như khi ẩn; CI ghim action theo SHA, `persist-credentials: false`; thêm Dependabot.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental -warnaserror` 0 warning; `dotnet test -c Release` 98 passed, 0 failed, 1 skipped có chủ đích; harness ngoài repo (`App` dẫn xuất không chạy startup thật, 3 vòng x 30 s mỗi trạng thái, bản trước và sau chạy song song).
- Kết quả (thu nhỏ, trước → sau): cấp phát 6,1–10,7 → 3,6–3,8 KB/s; working set 45–117 → 13–22 MB; CPU 1,0–16,0 → 1,0–5,7 ms/s (nhiễu mạnh, không dùng để kết luận).
- Vấn đề còn lại: chưa bấm nút thu nhỏ thật trên desktop; chưa miễn trừ hẹp hơn cho NU1903/NU1904 (cần chủ repo quyết định); Secret scanning, Push protection, Dependabot alerts phải do chủ repo bật; CI mới chưa chạy trên GitHub.
- Bước tiếp theo: tạo PR khi người dùng yêu cầu.

## 2026-12-03 — R5 — Icon tray: theme sáng/tối, glyph đều nét, mở cửa sổ từ tray

- Mục tiêu: sửa các phát hiện đã kiểm chứng về tray trong đợt đánh giá giao diện.
- Files thay đổi: `Services/TrayIconRenderer.cs`, `Services/TrayIconService.cs`, `Services/TaskbarTheme.cs` (mới), `Services/TrayIconCache.cs` (mới), `Services/SingleInstance.cs` (mới), `Services/NetworkSpeedReader.cs`, `App.xaml.cs`, tests (`RendererTests`, `ReaderTests`, `NativeTrayTests`; `TrayTests`, `SingleInstanceTests` mới), `AGENTS.md`, `README.md`, `RELEASE_CHECKLIST.md`.
- Thay đổi chính: icon dùng hổ phách đậm `#7A5200` trên taskbar sáng; 3 chữ số dùng glyph 4×7 có khoảng cách; layout riêng cho canvas 16/20/24 và phóng theo hệ số nguyên; nhấp đúp/chọn bằng bàn phím mở cửa sổ, `Open` in đậm; chạy lần hai mở cửa sổ đang chạy; không có adapter được tính thì tooltip ghi "No included adapter", nhiều adapter ghi "N included adapters". Golden hash chụp lại: 403@16, 88@20, 999@24; thêm hash mới cho 20/24 px và biến thể sáng.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental` 0 warning; `dotnet test -c Release` 134 passed, 0 failed, 1 skipped có chủ đích; chạy riêng `NativeTrayTests` với `NDT_DESKTOP_TESTS=1` pass (đổi theme giả, TaskbarCreated, nhấp đúp và NIN_KEYSELECT gửi vào HWND của icon test); bản probe ngoài repo (mutex/APPDATA/startup store riêng) chạy lần hai khi cửa sổ chưa tạo, đang thu nhỏ và đang ẩn.
- Kết quả: cả ba lần chạy sau đều tự thoát và instance đầu hiện cửa sổ ở trạng thái Normal.
- Vấn đề còn lại: chưa đổi theme Windows thật; chưa nhấp đúp/Enter thật trên icon tray; DPI 125%/150% thật chưa kiểm tra; High Contrast ngoài phạm vi.
- Bước tiếp theo: chạy `RELEASE_CHECKLIST.md` trên desktop thật.

## 2026-12-03 — R6 — Cửa sổ: layout, bàn phím, trợ năng, theme

- Mục tiêu: sửa các phát hiện còn lại về cửa sổ .NET trong đợt đánh giá giao diện.
- Files thay đổi: `MainWindow.xaml`, `MainWindow.xaml.cs`, `Themes/Dark.xaml`, `Themes/HighContrast.xaml`, `Services/Native/WindowApi.cs` (ba file mới), `Services/WindowsStartupService.cs`, `Services/DownloadMonitorService.cs`, `Services/NetworkSpeedReader.cs`, `Services/NetworkStatisticsProvider.cs`, `Services/IHotAdapterProvider.cs`, `Models/AdapterRow.cs`, tests (`DesktopIntegrationTests`, `FastPathTests`, `StartupTests`, `AdapterRowTests`), `AGENTS.md`, `README.md`, `RELEASE_CHECKLIST.md`.
- Thay đổi chính: ô bảng có padding và căn giữa; ba chấm + tooltip; cột Name/Reason/Description co giãn, Reason lên trước; mũi tên sort; cột Included hiện Yes/No; style tối cho ComboBox, menu, thanh cuộn, tooltip, thanh tiêu đề; theo High Contrast; kẹp theo vùng làm việc, gọn lại và cuộn khi thấp; Esc ẩn xuống tray, nút X báo khi tray chưa sẵn sàng; access key (bắt buộc Alt); Tab rời bảng, giữ focus ô khi refresh; tên cho trình đọc màn hình; menu đánh dấu chế độ hiện tại và không mở ở header/vùng trống; badge STARTING/MEASURING/LIVE/OFFLINE/NO ADAPTER; hướng dẫn khi không có adapter được tính và khi bảng rỗng; Refresh đọc đủ mọi adapter mà không reset mốc; Start with Windows chỉ tick khi mục Run trỏ đúng EXE này.
- Kiểm tra đã chạy: `dotnet build -c Release` 0 warning; `dotnet test -c Release` 142 passed, 0 failed, 1 skipped có chủ đích; probe ngoài repo (tray và startup store giả, settings tạm, cửa sổ ngoài màn hình, chụp riêng cửa sổ/popup của probe).
- Kết quả: ở 800x650 thấy khoảng 8 dòng adapter (trước khoảng 3); ảnh probe xác nhận mũi tên sort, menu/dropdown tối, trạng thái NO ADAPTER; chữ cái không kèm Alt không kích hoạt nút.
- Vấn đề còn lại: chưa bật High Contrast thật (mới kiểm ánh xạ màu hệ thống ở theme sáng); chưa chạy ở DPI 125–200% thật; chưa thử bằng bàn phím/chuột thật và Narrator.
- Bước tiếp theo: chạy `RELEASE_CHECKLIST.md` trên desktop thật.

## 2026-12-03 — R7 — Sửa theo đánh giá độc lập: focus bàn phím, menu, snap, icon High Contrast

- Mục tiêu: sửa các lỗi mà lần đánh giá lại R5/R6 tìm ra.
- Files thay đổi: `MainWindow.xaml.cs`, `Services/TaskbarTheme.cs`, `Services/TrayIconService.cs`, `Services/TrayIconCache.cs`, `Services/TrayIconRenderer.cs`, tests (`DesktopIntegrationTests`, `TrayTests`), `AGENTS.md`, `README.md`, `RELEASE_CHECKLIST.md`.
- Thay đổi chính: Tab/Shift+Tab vào bảng vẫn đúng sau khi view refresh; focus được giữ khi tập adapter đổi lúc cửa sổ ẩn hoặc mất focus (chỉ trả lại khi cửa sổ có focus, không giành focus); dòng đang focus bị lọc mất thì sang dòng gần nhất, bảng rỗng thì sang filter; Shift+F10/phím Menu chạy cả khi ô được focus mà dòng chưa chọn; cửa sổ snap không bị co/dời khi mở lại hoặc đổi DPI; icon tray dùng màu chữ hệ thống khi High Contrast. Golden hash không đổi.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental` 0 warning; `dotnet test -c Release` 143 passed, 0 failed, 1 skipped có chủ đích; `NativeTrayTests` với `NDT_DESKTOP_TESTS=1` pass; probe ngoài repo (cửa sổ ngoài màn hình, startup store giả, settings tạm) gửi WM_KEYDOWN thật cho Tab/Shift+Tab, Shift+F10, phím Menu, ẩn/mở lại, mất/trả focus, dòng bị lọc mất, và hình học cửa sổ snap giả lập.
- Kết quả: các kịch bản trên đều giữ focus trong bảng và phím mũi tên chạy tiếp.
- Vấn đề còn lại: chưa bật High Contrast thật; chưa snap thật trên Windows; hai app (.NET và Rust) vẫn dùng chung `settings.json` và giá trị Run, muốn tách hay coi bản Rust thay thế .NET cần chủ repo quyết định.
- Bước tiếp theo: chạy `RELEASE_CHECKLIST.md` trên desktop thật.

## 2026-12-04 — R8 — Lấp lỗ hổng test theo kiểm mutant

- Mục tiêu: bổ sung test cho các mutant còn sống sau đợt audit test và đợt chạy dotnet-stryker.
- Files thay đổi: tests (`AppStartupTests`, `IpHelperApiTests`, `DesktopIntegrationTests.Desktop.cs`, `DesktopIntegrationTests.Window.cs` mới; các file test hiện có), seam nhỏ trong `App.xaml.cs`, `MainWindow.xaml.cs`, `Services/DownloadMonitorService.cs`, `Services/MemoryTrimmer.cs`, `Services/SettingsService.cs`, `Services/StartupStore.cs`, `Services/TaskbarTheme.cs`, `Services/TrayIconService.cs`.
- Thay đổi chính: smoke test cửa sổ chạy trên Windows desktop riêng không hiển thị; hành vi sản phẩm giữ nguyên.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental` 0 warning; `dotnet test -c Release` 220 passed, 0 failed, 1 skipped có chủ đích (3 lần liên tiếp); mutant tay trên bản sao ngoài repo.
- Kết quả: các mutant ưu tiên cao và các mutant mục tiêu mới đều bị test bắt.
- Vấn đề còn lại: chưa chạy trên CI; `NativeTrayTests` chưa chạy; dotnet-stryker mới cài global, chưa đưa vào repo/CI.
- Bước tiếp theo: review và mở PR khi được yêu cầu.

## 2026-12-04 — R9 — Không ghi đè settings hỏng khi sao lưu thất bại

- Mục tiêu: file `settings.json` hỏng mà không sao được sang `.corrupt` thì lần lưu sau không được thay nó bằng mặc định.
- Files thay đổi: `Services/SettingsService.cs`, `tests/NetworkDownloadTray.Tests/SettingsServiceTests.cs`.
- Thay đổi chính: sao lưu thất bại thì chặn lưu giống trường hợp file không đọc được; lần đọc sau sao lưu được thì lưu lại bình thường.
- Kiểm tra đã chạy: `dotnet build -c Release` và `dotnet test -c Release`.
- Kết quả: test mới xác nhận file hỏng được giữ nguyên.
- Vấn đề còn lại: `SetEnabled(false)` vẫn xóa giá trị Run kể cả khi bản sao khác vừa đăng ký lại.
- Bước tiếp theo: PR.

## 2026-12-04 — R10 — Dọn code thừa, trùng lặp và comment cũ

- Mục tiêu: dọn các mục còn sót đã được kiểm chứng.
- Files thay đổi: `Services/SingleInstance.cs`, `Services/TrayIconService.cs`, `Services/MemoryTrimmer.cs`, tests (`DesktopIntegrationTests`, `DesktopIntegrationTests.Window.cs`, `RendererTests`, `SettingsServiceTests`, `MemoryTrimTests`, `MonitorTests`; `TestDispatcher.cs` mới; xóa `AppSettingsTests.cs`), `AGENTS.md` (trỏ `RunOnDispatcher` sang `TestDispatcher.cs`).
- Thay đổi chính: bỏ attribute tìm DLL trùng với mức assembly, bộ đếm `TrimCount`, `using` và dòng test không kiểm gì; sửa hai comment cũ; xóa 2 test đã được test khác bao phủ, rút gọn và đổi tên 1 test; dùng chung `InTemporaryDirectory` và `TestDispatcher`. Hành vi sản phẩm và golden hash giữ nguyên.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental` 0 warning, 0 error; `dotnet test -c Release` 218 passed, 0 failed, 1 skipped có chủ đích.
- Kết quả: giảm 2 test, các assertion còn lại vẫn được kiểm.
- Vấn đề còn lại: chưa chạy trên CI; `NativeTrayTests` chưa chạy.
- Bước tiếp theo: review và mở PR khi được yêu cầu.

## 2026-12-04 — R11 — Chỉ xóa mục Run của chính bản này; đóng các gate tự động

- Mục tiêu: xử lý các việc còn dở không cần quyết định sản phẩm hay thao tác desktop thủ công.
- Files thay đổi: `Services/WindowsStartupService.cs`, `tests/NetworkDownloadTray.Tests/StartupTests.cs`, `AGENTS.md`, `PLAN.md`, `OPTIMIZATION_PLAN.md`, `RELEASE_CHECKLIST.md`.
- Thay đổi chính: `SetEnabled(false)` chỉ xóa giá trị Run khi nó đang trỏ tới EXE này (xử lý vấn đề còn lại của R9); cập nhật các dòng tài liệu đã cũ (CI đã chạy, đợt 3 đã làm).
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental -warnaserror` 0 warning; `dotnet test -c Release` 220 passed, 0 failed, 1 skipped có chủ đích (sau khi merge master có R10); `NativeTrayTests` với `NDT_DESKTOP_TESTS=1` pass; publish profile `win-x64` thành công (runtime pack 10.0.15).
- Vấn đề còn lại: EXE đã publish chưa chạy thử; các mục desktop thủ công trong `RELEASE_CHECKLIST.md`; chủ repo cần quyết định về bản Rust/.NET dùng chung settings và Run, miễn trừ NU1903/NU1904, bật secret scanning/Dependabot alerts.
- Bước tiếp theo: PR.

## 2026-12-04 — R12 — Test hình học và dữ liệu xấu cho cửa sổ

- Mục tiêu: kiểm bằng hình học thay vì chỉ hỏi phần tử có trong cây giao diện, với dữ liệu giống trường hợp xấu.
- Files thay đổi: `tests/NetworkDownloadTray.Tests/DesktopIntegrationTests.Layout.cs` (mới), `DesktopIntegrationTests.cs`.
- Thay đổi chính: 7 cỡ cửa sổ (640x420 đến 1000x745), bật/tắt bảng, theme tối và High Contrast; 60 adapter tên dài có dấu/CJK, bộ đếm lớn, đường dẫn startup và lỗi tray dài; kiểm không bị cắt, không chồng nhau, cuộn tới được; focus ở dòng ngoài vùng ảo hóa. `NDT_TEST_ARTIFACTS=<thư mục>` xuất ảnh từng cảnh, giữ đúng lề.
- Kiểm tra đã chạy: `dotnet build -c Release --no-incremental` 0 warning; `dotnet test -c Release` 3 lần, 220 passed, 0 failed, 1 skipped có chủ đích (assertion mới nằm trong smoke test sẵn có); đã mở xem một phần ảnh.
- Kết quả: các cảnh đều đạt; ảnh 640x420 cho thấy thumb cuộn dọc của bảng (theme tối) bị cắt còn vài pixel, chưa sửa.
- Chưa kiểm: cửa sổ rộng hơn 1000 hoặc cao hơn 745, DPI 125–200%, High Contrast thật, menu/dropdown đang mở, chưa chạy trên CI.
- Bước tiếp theo: PR khi được yêu cầu.

## 2026-12-04 — R13 — Thumb cuộn bị cắt khi danh sách dài (theme tối)

- Mục tiêu: thumb cuộn dọc của bảng không còn bị cắt còn vài pixel ở cửa sổ thấp với nhiều adapter.
- Files thay đổi: `Themes/Dark.xaml`, `tests/NetworkDownloadTray.Tests/DesktopIntegrationTests.Layout.cs`.
- Thay đổi chính: `Track` tính độ dài thumb và chỉ chặn dưới bằng nửa kích thước nút cuộn hệ thống, nên `MinHeight="24"` trên thumb chỉ làm nó bị cắt; thay bằng ghi đè giá trị đó (48) trong `Track.Resources` cho cả hai chiều. Test kiểm thumb dài ít nhất 24 và không bị cắt; khi assertion trong phần stress thất bại, hộp thoại "Tray is unavailable" lúc đóng app không còn che thông báo thật.
- Kiểm tra đã chạy: test mới thất bại trước khi sửa (`dark-640x420-grid`); sau khi sửa `dotnet build -c Release --no-incremental` 0 warning, `dotnet test -c Release` 220 passed, 0 failed, 1 skipped có chủ đích; mở xem ảnh trước và sau.
- Chưa kiểm: kéo thumb bằng chuột thật, DPI 125–200%, chưa chạy trên CI.
- Bước tiếp theo: PR khi được yêu cầu.

## 2026-12-05 — R14 — Quy tắc review giao diện

- Mục tiêu: ghi 6 quy tắc review UI (người dùng đồng ý) kèm phần test hiện chưa đáp ứng.
- Files thay đổi: `AGENTS.md`.
- Thay đổi chính: mục "UI review rules" trỏ tới các helper trong `DesktopIntegrationTests.Layout.cs`.
- Kiểm tra đã chạy: chỉ đổi tài liệu, không build/test lại trên máy.
- Bước tiếp theo: PR.

## 2026-12-05 — R15 — CI bỏ qua build Windows khi chỉ đổi tài liệu

- Mục tiêu: PR chỉ đổi file không ảnh hưởng build không còn chạy job Windows.
- Files thay đổi: `.github/workflows/ci.yml`.
- Thay đổi chính: job `changes` (ubuntu) liệt kê file đổi; `build-test` bỏ qua chỉ khi mọi file là `*.md`, `LICENSE` hoặc `.github/dependabot.yml` (job bị bỏ qua vẫn báo check bắt buộc). Lỗi khi lọc thì vẫn build. Mỗi push lên `master` có nhóm concurrency riêng để push tài liệu không hủy build của code vừa merge; PR vẫn hủy run cũ.
- Số đo trước (job `build-test`): 53–138 s cho 8 run gần nhất được đo; PR #16 chỉ đổi tài liệu mất 122 s cả run.
- Kiểm tra đã chạy: chạy đoạn script lọc trên máy với các commit cũ và các trường hợp base sai; chưa chạy trên GitHub.
- Không làm: cache NuGet (restore chỉ 4–5 s, cần thêm lock file); giữ run trên `master` sau merge vì branch protection không bắt PR cập nhật với base.
- Bước tiếp theo: PR.

## 2026-12-09 — R16 — Rà soát tài liệu và bổ sung ghi chép còn thiếu

- Mục tiêu: đối chiếu toàn bộ tài liệu với code, workflow CI và test; ghi lại các thay đổi chưa có mục.
- Files thay đổi: `AGENTS.md`, `OPTIMIZATION_PLAN.md`, `IMPLEMENTATION_HISTORY.md`.
- Thay đổi chính:
  - Bổ sung cho PR #6 (2026-12-03, chưa có mục riêng): `DownloadMonitorService` theo dõi khóa phiên (`_locked`) và ngắt kết nối (`_disconnected`) riêng, nên kết nối lại khi màn hình còn khóa không tiếp tục lấy mẫu; Suspend vẫn chỉ reset. Test thêm trong `MonitorTests.cs`.
  - Ghi nhận PR #18 và #19 (2026-12-09): quy tắc làm việc trong `AGENTS.md` và `docs/DECISIONS.md` (D1–D5).
  - `AGENTS.md`: nút "Minimize to Tray" (không phải nút Minimize của thanh tiêu đề) đi qua `HideToTray`; bỏ số 2,6 KB của lần đọc đầy đủ vì không có số đo ghi lại (ghi chép chỉ có ~0,65 ms; 3,1 KB là số trước đường nhanh); nêu rõ `OPTIMIZATION_PLAN.md` mục 1–8 là bản tiếng Anh gốc.
  - `OPTIMIZATION_PLAN.md`: mục thiết kế Suspend và bảng rủi ro khớp với code (Suspend chỉ reset); tuổi tối đa của cache là 10 phút (30 s chỉ khi adapter không có hàng native).
- Kiểm tra đã chạy: đối chiếu `README.md`, `AGENTS.md`, `CLAUDE.md`, `docs/DECISIONS.md`, `PLAN.md`, `OPTIMIZATION_PLAN.md`, `RELEASE_CHECKLIST.md`, `IMPLEMENTATION_HISTORY.md` với code, csproj, pubxml, `ci.yml`, test và `git log`; mọi liên kết tương đối còn đúng; mỗi phát hiện được một lượt kiểm chứng phản biện. Chỉ đổi tài liệu.
- Chưa kiểm: số đo hiệu năng (không chạy lại benchmark), cài đặt branch protection trên GitHub, số test/thời gian CI cũ.
- Bước tiếp theo: PR.

## 2026-12-28 — R17 — Giảm RAM và JIT lúc chạy

- Mục tiêu: giảm RAM, CPU khởi động mà không đổi hành vi.
- Files thay đổi: `App.xaml.cs`, `NetworkDownloadTray.csproj`, `Properties/PublishProfiles/portable.pubxml`, `AGENTS.md`, `docs/DECISIONS.md` (D6).
- Thay đổi chính: WPF render phần mềm; tắt TieredPGO và EventSource; bản portable ReadyToRun x64.
- Số đo: private bytes khi cửa sổ mở ~55–60 MB xuống ~34–36 MB; method JIT lúc chạy 121 xuống 37.
- Kiểm tra đã chạy: build Release 0 cảnh báo; test 220 đạt, 1 bỏ qua (`NativeTrayTests`).
- Chưa kiểm: nhìn bằng mắt khi render phần mềm (scroll thumb, High Contrast, cửa sổ snap), trạng thái ẩn + trim, CPU của riêng TieredPGO/EventSource.
- Không làm: bỏ closure mỗi tick và source-generated JSON (lợi ích nhỏ, chưa xong).
- Bước tiếp theo: PR.
