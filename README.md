# Teleinsta

App Windows cá nhân để nhắn tin Messenger và Instagram với giao diện thay đổi được (Zalo, Telegram, Slack, Microsoft Teams, Lark, WhatsApp và thêm sau).

Trạng thái: nhận và gửi tin, thông báo, khay hệ thống và bộ cài đã xong; gửi và nhận với tài khoản thật chưa được xác nhận.

- [Bản thiết kế](docs/superpowers/specs/2026-12-22-teleinsta-design.md)
- [Hướng dẫn cho Claude](CLAUDE.md)

## Chạy thử

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-connector.ps1
```

```powershell
dotnet run --project src/Teleinsta.App
```

## Tạo bộ cài

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-installer.ps1
```

Kết quả là một file `artifacts/installer/Setup.exe`, chép sang máy Windows 10/11 64-bit khác rồi mở. File chưa ký số nên Windows có thể cảnh báo: chọn "Thông tin thêm", "Vẫn chạy".

## Phát triển

Cần Windows 10/11 64-bit, Git, .NET 10 SDK và Go.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/setup.ps1
```

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify.ps1
```

Thư mục `connector/` dùng giấy phép AGPL-3.0. Chỉ dùng cá nhân, không phát hành: giao diện mô phỏng tên và hình ảnh của app khác.

Icon và hình nền trong `themes/telegram/assets/` lấy từ Telegram Desktop (GPL-3.0). Font Open Sans trong đó lấy từ bản đi kèm Telegram Desktop. Icon của giao diện Zalo là hình tự vẽ lại; `app.ico` của cả hai là biểu tượng của app gốc. Icon của giao diện Slack, Teams, Lark và WhatsApp, kể cả `app.ico`, và hình nền của WhatsApp là hình tự vẽ lại.
