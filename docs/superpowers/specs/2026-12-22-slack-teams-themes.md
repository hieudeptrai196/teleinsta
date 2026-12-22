# Giao diện Slack và Microsoft Teams: kế hoạch

Ngày: 2026-12-22. Trạng thái: đã duyệt và đã dựng; người dùng chưa xem lại.
Bổ sung cho [bản thiết kế chính](2026-12-22-teleinsta-design.md), mục 4.

Dựng theo ảnh trên trang chính thức của Slack và Microsoft (bản sáng), vì chưa có ảnh chụp app thật.
Chưa có ảnh mẫu cho: bản tối của cả hai app, thông báo. Các phần đó làm theo suy đoán.
Icon của hai gói là hình tự vẽ, không phải icon gốc. Slack dùng Segoe UI thay cho Lato.
Màu dùng thật nằm trong `Colors.xaml` của từng gói; màu ở mục 2 và 3 là bản nháp ban đầu.

## 1. Kết quả cần đạt

- Có thêm `themes/teams/` và `themes/slack/`, chọn được trong Cài đặt, có sáng và tối.
- Người liếc qua màn hình nghĩ là đang làm việc trên Slack hoặc Teams.
- Mọi tính năng đang có vẫn dùng được: tìm, gửi, trả lời, cảm xúc, ảnh, file, voice, tải tin cũ, thông báo.
- Zalo và Telegram không đổi.

Không làm: kênh, thread, lịch, cuộc gọi. Các nút đó chỉ là hình cho giống, bấm không có gì xảy ra.

## 2. Teams

```
┌──────────────────────────────────────────────────────────┐
│ [icon]            [ Tìm kiếm            ]     (ảnh) _ □ x │
├────┬───────────────┬─────────────────────────────────────┤
│Hoạt│ Trò chuyện    │ (ảnh) Khánh Linh   Trò chuyện | Tệp  │
│động│ [Chưa đọc]... │─────────────────────────────────────│
│Chat│ (o) Linh 14:05│ (o) Khánh Linh 14:02                 │
│Nhóm│     Oke, 3 giờ│     [bong bóng xám]                  │
│Lịch│ (o) Team  T2  │              14:05 [bong bóng tím] ✓ │
│Tệp │     Huy: ...  │                                      │
│    │               │ [ Nhập tin nhắn        😊 📎  ➤ ]    │
└────┴───────────────┴─────────────────────────────────────┘
```

- Dựng từ gói `zalo`: cũng có thanh dọc, danh sách và khung chat.
- Danh sách: ảnh tròn, chấm trạng thái, tên, giờ, dòng xem trước. Chưa đọc thì chữ đậm.
- Bong bóng: của người khác màu xám bên trái, của mình tím nhạt bên phải; tên và giờ nằm trên bong bóng.
- Đã gửi là dấu tích, đã xem là hình con mắt.
- Chữ Segoe UI, có sẵn trong Windows. Giao diện tiếng Việt.
- Màu nháp: tím `#5B5FC7`, nền sáng `#F5F5F5`, nền tối `#1F1F1F`.

Không cần sửa phần lõi.

## 3. Slack

```
┌──────────────────────────────────────────────────────────┐
│ (nền tím)         [ Search              ]           _ □ x │
├────┬───────────────┬─────────────────────────────────────┤
│Home│ Workspace  ▾  │ Khánh Linh                          │
│DMs │ ▾ Channels    │ Messages   Files                    │
│Act.│   # Gia đình  │──────────── Today ▾ ────────────────│
│Lat.│   # Team ..128│ [ảnh] Khánh Linh  14:02              │
│More│ ▾ Direct mess.│       Cuối tuần này rảnh không?      │
│    │   [ảnh] Linh  │ [ảnh] Tên mình  14:05                │
│    │   [ảnh] Nam  2│       Rảnh chiều chủ nhật nha        │
│(me)│               │       [👍 1]                         │
│    │               │ [ Message Khánh Linh     Aa 😊 📎 ➤ ]│
└────┴───────────────┴─────────────────────────────────────┘
```

- Khác hẳn hai gói cũ: không có bong bóng, tin của mình cũng nằm bên trái. Ảnh đại diện vuông bo góc.
- Danh sách chỉ một dòng mỗi chat, **không hiện nội dung xem trước**. Kín đáo nhất trong bốn giao diện.
- Nhóm chat hiện như kênh (`#`), chat riêng nằm ở "Direct messages".
- Slack không có "đã xem" nên không hiện. "Chưa gửi được" và "Chưa rõ đã gửi hay chưa" **vẫn phải hiện rõ**.
- Màu nháp: tím `#3F0E40`, chữ `#1D1C1D`, xanh gửi `#007A5A`.
- Font gốc là Lato. Thêm font cần tải về, hỏi trước; chưa có thì dùng Segoe UI.
- Bộ kiểm tra cấm chữ "Threads" (trùng tên một mạng), nên bỏ mục đó khỏi thanh bên. Không nới bộ kiểm tra.

### Vì sao giao diện này dễ gửi nhầm hơn
Tin hai bên trông giống nhau và danh sách chỉ có một dòng. Vì vậy tên người nhận hiện ở cả tiêu đề lẫn ô nhập ("Message Khánh Linh"). Mở chat vẫn chỉ bằng `OpenChatCommand`. Rê chuột vào tên chat vẫn thấy tên mạng.

## 4. Phần dùng chung cần thêm cho Slack

Ba việc này nằm ngoài `themes/`, nên cần duyệt riêng. Chỉ thêm, không đổi tên hay xóa gì, nên giữ `contractVersion` là 1.

| Việc | Lý do | Cách làm |
|---|---|---|
| Tên của mình | Slack hiện tên cạnh tin của mình. Hiện app không có tên này: dữ liệu giả để trống, còn bộ kết nối trả "Người dùng" nếu không biết | Thêm ô "Tên hiển thị của tôi" trong Cài đặt, chỉ lưu trên máy. Để trống thì hiện "You" |
| Chữ tiếng Anh | Slack không có tiếng Việt, nhưng "Hôm nay", "Bạn", "Hình ảnh" do app tạo ra, gói giao diện không sửa được | Thêm mục không bắt buộc `language` trong `theme.json`, mặc định `vi`. Đổi giao diện thì tạo lại các nhãn này |
| Test danh sách gói | `ThemeTests` ghi cứng chỉ có `telegram` và `zalo` | Thêm hai gói mới vào test; thêm vào danh sách kiểm tra của `build-installer.ps1` |

Chia "Channels" và "Direct messages" dự kiến làm ngay trong XAML bằng cách gom theo `IsGroup`. Đã thử bằng `ShellTests`: thứ tự đúng khi có tin mới, 600 chat chỉ dựng các dòng đang thấy.

## 5. Thứ tự làm

1. **Ảnh mẫu.** Có ảnh chụp cả hai app, sáng và tối. Xem mục 6.
2. **Teams.** Khung cửa sổ, danh sách, tiêu đề, bong bóng, ô nhập, thông báo. Dừng cho người dùng xem ảnh so sánh.
3. **Thử gom nhóm danh sách** cho Slack bằng một bản nháp.
4. **Phần dùng chung** ở mục 4, viết test trước.
5. **Slack.** Thứ tự như Teams. Dừng cho người dùng xem ảnh so sánh.
6. **Kiểm tra cuối**, cập nhật bản thiết kế chính, CLAUDE.md và README.

Teams làm trước vì gần giống gói có sẵn và không đụng phần chung.

## 6. Cần từ người dùng

- Ảnh chụp Slack và Teams trên máy tính: danh sách kèm khung chat, sáng và tối, và một thông báo. **Che tên và nội dung thật.** Không đưa ảnh vào repo.
- File icon của hai app, hoặc cho biết máy nào đã cài để lấy từ đó. Icon gốc chỉ dùng cá nhân, giống hai gói hiện có.

## 7. Kiểm tra

Mỗi giao diện chụp bằng `--shot` với dữ liệu giả, sáng và tối:

- Chat riêng, nhóm, chat trống, tên dài, tin rất dài, emoji, ảnh dọc và ngang, 128 tin chưa đọc.
- Cửa sổ 720x480 và 1100x720, tỉ lệ 100% và 150%.
- Tin gửi lỗi, tin chưa rõ kết quả, thông báo, màn hình Cài đặt.
- Cuộn lên tải tin cũ không bị nhảy (`--up`).
- Đổi qua lại bốn giao diện khi đang gõ dở: chat đang mở và chữ đang gõ còn nguyên.
- Rà ảnh: không có tên hay logo của mạng nguồn.

Xong khi `verify.ps1` đạt và người dùng đã xem ảnh của cả hai giao diện.
