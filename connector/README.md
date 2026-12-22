# Bộ kết nối

Chương trình riêng để Teleinsta gửi và nhận tin từ Messenger và Instagram. App chạy nó ngầm và nói chuyện qua stdin/stdout, mỗi dòng một JSON (xem `protocol.go`).

- Lệnh `send` và `react` làm đúng một lần, không tự gửi lại. Lỗi bắt đầu bằng `rejected:` nghĩa là chắc chắn chưa gửi; mọi lỗi khác là chưa rõ.
- Không báo "đã xem" khi mở chat. Khi trả lời, mạng có thể tự tính là đã xem.
- Dữ liệu nằm trong kho SQLite được mã hóa toàn bộ. App giữ khóa và khóa đó được Windows bảo vệ (DPAPI).
- Dùng thư viện [mautrix-meta](https://github.com/mautrix/meta) qua khung `bridgev2`. Thêm mạng mới: thêm một mục trong `networks.go`.
- Giấy phép: AGPL-3.0 (`LICENSE`), theo thư viện gốc. Nếu đưa file chạy cho người khác thì phải kèm mã nguồn thư mục này.

Build: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-connector.ps1`
