---
paths:
  - "**/*.cs"
  - "**/*.csproj"
  - "**/*.props"
---
# C#

- Nullable bật, cảnh báo là lỗi. Không tắt cảnh báo nếu không ghi lý do ngay cạnh.
- I/O dùng `async` và nhận `CancellationToken`. Không dùng `.Result`, `.Wait()`; `async void` chỉ cho event handler.
- `Teleinsta.Core` không tham chiếu WPF, HTTP hay định dạng của bộ kết nối.
- Định dạng của bộ kết nối chỉ sống trong Providers và được chuyển sang kiểu của Core tại biên.
- Cập nhật giao diện trên UI thread; việc nặng chạy ngoài UI thread.
- ViewModel là hợp đồng với gói giao diện: đổi tên hoặc xóa thuộc tính công khai thì phải tăng `contractVersion` và sửa mọi gói có sẵn.
- Không nuốt exception. Lỗi người dùng gặp phải có câu báo dễ hiểu và cách xử lý.
