---
paths:
  - "themes/**"
---
# Gói giao diện

Bắt buộc có `theme.json`, `Layout.xaml`, `Colors.xaml`, `Strings.xaml`. `Layout.xaml` phải có `ShellTemplate` (cửa sổ chính) và `ToastTemplate` (thông báo, dữ liệu là `NotificationViewModel`).

`theme.json`:
```json
{
  "id": "telegram",
  "name": "Telegram",
  "contractVersion": 1,
  "windowTitle": "Telegram",
  "icon": "assets/app.ico",
  "notificationStyle": "telegram"
}
```

- `language` (không bắt buộc): `vi` hoặc `en`, cho các chữ do app tạo ra như "Hôm nay", "Bạn". Mặc định `vi`.
- `id` trùng tên thư mục, chỉ dùng chữ thường, số và dấu `-`.
- Chỉ XAML, JSON, ảnh và font. Không `x:Class`, `x:Code`, `ObjectDataProvider`, file `.cs` hay `.dll`.
- Mở chat bằng `OpenChatCommand` khi bấm trọn một dòng; không bind `SelectedItem`, vì kéo chuột hay đổi thứ tự danh sách có thể làm gửi nhầm người.
- Hành vi đi qua binding và command. Thiếu dữ liệu thì bổ sung vào ViewModel dùng chung, không lách trong theme.
- Không viết tên Instagram, Messenger, Facebook, Meta, Threads, Beeper trong file hay tên file. Tên mạng khi rê chuột lấy từ binding.
- Màu đặt trong `Colors.xaml` (có sáng và tối), chữ đặt trong `Strings.xaml`; không viết thẳng trong `Layout.xaml`.
- Ảnh trong XAML dùng `BitmapImage` với `CacheOption="OnLoad"`, nếu không app sẽ khóa file khi đang chạy.
- Danh sách chat và tin nhắn phải giữ virtualization: `ScrollViewer` tự viết trong template cần `CanContentScroll="True"`; chia nhóm thì thêm `IsVirtualizingWhenGrouping`.
- Kiểm tra với: tên dài, tin rất dài, emoji, ảnh dọc/ngang, nhóm, chat trống, 100+ chưa đọc, cửa sổ nhỏ, DPI 100% và 150%.
