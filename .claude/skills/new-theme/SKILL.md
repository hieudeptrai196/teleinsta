---
name: new-theme
description: Thêm một gói giao diện mới cho Teleinsta (Viber, WhatsApp, ...). Dùng khi người dùng muốn thêm giao diện hoặc sao chép một giao diện có sẵn thành giao diện mới.
---
# Thêm giao diện

1. Xin hoặc xem ảnh chụp bản máy tính của app cần giống: danh sách chat, khung chat, sáng và tối. Không dựng theo trí nhớ khi chưa có ảnh.
2. Đọc `.claude/rules/themes.md` và một gói gần giống nhất trong `themes/`.
3. Tạo `themes/<id>/` với đủ bốn file bắt buộc và `assets/`.
4. Dựng theo thứ tự: khung cửa sổ, danh sách chat, tiêu đề chat, bong bóng, ô nhập, thông báo.
5. Nếu cần dữ liệu mà ViewModel chưa có, dừng lại và báo: đó là thay đổi lõi, không thuộc gói giao diện.
6. Chạy `scripts/check-themes.ps1`, rồi mở app với FakeProvider và so ảnh chụp với ảnh gốc.
7. Đưa người dùng xem ảnh so sánh và nêu các điểm còn khác.

Đạt khi app nhận giao diện mà không phải sửa file nào ngoài `themes/<id>/`.
