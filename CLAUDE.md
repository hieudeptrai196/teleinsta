# Teleinsta

App Windows native, dùng cá nhân: nhắn tin Messenger và Instagram dưới giao diện giống Zalo, Telegram, Slack, Teams, Lark hoặc WhatsApp.
Bản thiết kế: `docs/superpowers/specs/2026-12-22-teleinsta-design.md`. Đọc trước khi thêm tính năng; nếu code và thiết kế mâu thuẫn, dừng lại hỏi.

Trả lời người dùng bằng tiếng Việt, ít thuật ngữ.

## Trạng thái
Đã làm xong cả 4 giai đoạn: nhận và gửi tin, ảnh đại diện, thông báo, khay hệ thống, phím ẩn nhanh, bộ cài. Tất cả đã thử với mạng giả; **gửi và nhận với tài khoản thật chưa được xác nhận**. Bộ cài chưa thử trên Windows sạch. Giao diện Slack, Teams, Lark và WhatsApp dựng theo ảnh trên trang chính thức, chưa so với app thật. Chưa kết nối tài khoản nào thì app chỉ hiện màn đăng nhập; dữ liệu giả chỉ còn dùng khi chụp ảnh bằng `--shot`. Cập nhật mục này khi hoàn thành mỗi giai đoạn ở mục 9 của thiết kế.

## Ba nguyên tắc không được phá
1. **Không lộ nguồn.** Không tự hiện tên, logo hay tên miền của Instagram, Messenger, Facebook, Meta, Threads, Beeper trong giao diện, taskbar, thông báo. Ngoại lệ: tên mạng khi người dùng chủ động rê chuột vào tên chat, màn hình kết nối và màn đăng nhập (có tên và logo mạng), logo riêng của app ở đầu bảng Cài đặt, và link "Tác giả" ở cuối bảng đó (chỉ hiện chữ "Tác giả", không hiện địa chỉ).
2. **Thêm giao diện không sửa lõi.** Giao diện mới là một thư mục trong `themes/`.
3. **Không gửi nhầm, không gửi trùng.** Không tự gửi lại tin khi chưa rõ kết quả.

## Cấu trúc
```
src/Teleinsta.Core/       kiểu dữ liệu, IChatProvider, logic chat; không phụ thuộc WPF hay bộ kết nối
src/Teleinsta.Providers/  FakeProvider, LinkProvider
connector/                bộ kết nối viết bằng Go (teleinsta-link.exe), giấy phép AGPL
src/Teleinsta.App/        WPF, ViewModel, bộ nạp giao diện
themes/<id>/              gói giao diện
tests/                    test C# và test script
scripts/                  lệnh dùng chung
```
Phụ thuộc: `App -> Providers -> Core`. Không đi ngược.

## Lệnh
```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/setup.ps1         kiểm tra máy đủ công cụ chưa
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1        chạy toàn bộ kiểm tra
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/check-themes.ps1  chỉ kiểm tra gói giao diện
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-connector.ps1  build bộ kết nối, chạy trước khi build app
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-installer.ps1  tạo artifacts/installer/Setup.exe
dotnet run --project src/Teleinsta.App                                        mở app
```

## Cách làm việc
- Tính năng hoặc sửa lỗi ở Core/Providers: viết test trước, thấy test fail rồi mới sửa.
- Thay đổi giao diện: chạy app với FakeProvider và xem ảnh chụp thật trước khi nói là xong. Bản Debug có cờ `--shot`, xem `src/Teleinsta.App/ScreenshotRequest.cs`.
- Chỉ báo hoàn thành khi `verify.ps1` đã chạy và đạt. Nếu có bước SKIP, nói rõ bước nào.
- Hỏi trước khi: cài phần mềm, thêm thư viện NuGet hay Go, commit, push, hoặc gửi tin qua tài khoản thật.
- Script `.ps1` phải chạy được trên Windows PowerShell 5.1 và chỉ dùng ký tự ASCII.

Quy tắc chi tiết theo từng phần nằm trong `.claude/rules/`. Thêm giao diện: dùng skill `new-theme`.
