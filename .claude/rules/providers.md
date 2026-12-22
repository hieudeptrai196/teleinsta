---
paths:
  - "src/Teleinsta.Providers/**"
  - "connector/**"
  - "tests/**/*Provider*"
---
# Kết nối tin nhắn

- Thêm mạng mới (Threads, ...): thêm một mục trong `connector/networks.go`; nếu thư viện đó không theo khung `bridgev2` thì viết một `IChatProvider` khác và đăng ký trong `App.xaml.cs`. Không rẽ nhánh theo tên mạng ở Core, ViewModel hay theme.
- App và bộ kết nối nói chuyện bằng JSON từng dòng, xem `connector/protocol.go`. Đổi định dạng thì sửa cả `LinkProvider`.
- Đọc mã nguồn thư viện đúng phiên bản trong `go.mod` trước khi sửa lời gọi; không đoán.
- Lệnh `send` và `react` chỉ chạy khi người dùng tự bấm, và chỉ gọi mạng đúng một lần. Lỗi bắt đầu bằng `rejected:` nghĩa là chắc chắn chưa gửi; mọi lỗi khác là chưa rõ.
- Không báo "đã xem" khi mở chat. Muốn thêm thì hỏi người dùng trước.
- Bỏ qua sự kiện lạ và trường thừa, không để app chết.
- Gửi tin: timeout nghĩa là "chưa rõ", không phải "thất bại". Không tự gửi lại.
- Sự kiện có thể đến trùng hoặc sai thứ tự: khử trùng theo ID tin.
- Test tự động không bao giờ gọi mạng thật hay dùng tài khoản thật, kể cả với cookie bịa.
