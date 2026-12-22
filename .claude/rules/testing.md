---
paths:
  - "tests/**"
---
# Test

- Tên test nói rõ hành vi: `Send_WhenResultUnknown_DoesNotRetry`.
- Test kết quả nhìn từ ngoài, không test chi tiết nội bộ.
- Không phụ thuộc mạng, giờ hệ thống hay thứ tự chạy; không dùng `Thread.Sleep`.
- Sửa lỗi phải kèm test tái hiện lỗi đó.
- Không xóa, bỏ qua hay nới lỏng test chỉ để qua `verify.ps1`.
