# Release verification

## Tự động

- [x] Build Debug và Release.
- [x] Test công thức, reset/hotplug, filter/override.
- [x] Test settings hỏng/round-trip và startup store giả.
- [x] Test ICO alpha/mask, 1–4 chữ số, DPI sizes, 2.000 lần tạo/hủy icon.
- [x] WPF smoke: hiện số, ẩn/mở lại cửa sổ, reset measurements, shutdown.
- [x] Publish framework-dependent portable.
- [x] Publish win-x64 self-contained (2026-12-04, runtime pack 10.0.15; EXE đã publish chưa được chạy thử).

## Desktop thực tế — mục chưa tick là chưa xác nhận

- [x] Test native tray opt-in pass trong phiên Windows tương tác (2026-12-04; theme và thông điệp shell được giả lập).
- [ ] Chạy EXE đã publish; kiểm tra Open/Exit, X, minimize.
- [ ] Không có nền đen trên taskbar sáng/tối; đọc được 0, 46, 403, 1000.
- [ ] 100%, 125%, 150%, 200% DPI; primary/secondary monitors.
- [ ] Cửa sổ ở 150%/175%/200% nằm trọn trong vùng làm việc; kéo qua màn hình khác DPI vẫn đúng.
- [ ] Bàn phím thật: Tab/Shift+Tab qua bảng, Shift+F10, Alt+chữ cái, Esc; Narrator đọc tên dòng và badge.
- [ ] Bật Windows High Contrast khi app đang chạy: cửa sổ đổi màu và còn đọc được; icon tray đổi sang màu chữ hệ thống (thử cả theme đen và trắng).
- [ ] Snap cửa sổ nửa màn hình rồi nhấp đúp icon tray: cửa sổ giữ nguyên vị trí và kích thước.
- [ ] Đổi theme taskbar sáng/tối khi app đang chạy (cả lúc khóa phiên rồi mở lại): icon đổi màu ngay.
- [ ] Nhấp đúp và Enter (Win+B) trên icon tray mở cửa sổ; chạy EXE lần hai đưa cửa sổ đang chạy lên trước.
- [ ] Sleep/resume: mẫu đầu đo lại, không spike, icon vẫn hoạt động.
- [ ] Restart Explorer: icon tự xuất hiện trở lại.
- [ ] Wi-Fi/Ethernet/VPN đổi trạng thái: không đếm trùng, không cộng counter lịch sử.
- [ ] Auto start trỏ đúng bản publish; đăng xuất/đăng nhập chạy đúng.
- [ ] Disable trong Task Manager không bị ứng dụng tự bật lại.
- [ ] Đóng bằng Exit kết thúc process; không còn icon sau khi rê chuột.
- [ ] Chạy vài giờ: memory/USER/GDI handle không tăng đều.

## Đóng gói

1. Run tests Release.
2. Publish profile phù hợp.
3. Copy toàn bộ output vào thư mục ổn định.
4. Kiểm tra desktop ở trên rồi mới phân phối.
5. Nếu chưa tải được runtime, chỉ phân phối portable và ghi rõ cần .NET Desktop Runtime 10 x64.
6. Installer/signing không được thực hiện trong phiên này; release hiện là folder/zip.
7. Bản win-x64 đóng gói cố định .NET runtime: sau mỗi bản vá .NET hằng tháng, cập nhật SDK trước, publish lại, kiểm tra phiên bản runtime pack; nếu phân phối thì công bố kèm SHA-256 của file phát hành.
