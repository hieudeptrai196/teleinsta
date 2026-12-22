# Giao diện WhatsApp: kế hoạch

Ngày: 2026-12-22. Trạng thái: đã duyệt và dựng xong, chờ người dùng xem ảnh.
Bổ sung cho [bản thiết kế chính](2026-12-22-teleinsta-design.md), mục 4.

## 1. Kết quả cần đạt

- Có thêm `themes/whatsapp/`, chọn được trong Cài đặt, có sáng và tối, chữ tiếng Việt.
- Mọi tính năng đang có vẫn dùng được: tìm, lọc, gửi, trả lời, cảm xúc, ảnh, file, voice, tải tin cũ, thông báo.
- Các giao diện khác không đổi, không sửa phần lõi.

Không làm: cuộc gọi, trạng thái, kênh, cộng đồng, nhãn dán, ghi âm. Các nút đó chỉ là hình.

## 2. Ảnh mẫu đang có

| Phần | Ảnh mẫu |
|---|---|
| Bản sáng, Windows: thanh bên, danh sách, nhóm, bong bóng, ô nhập, nút góc cửa sổ | Đủ, trên [Microsoft Store](https://apps.microsoft.com/detail/9nksqgp7f2nh) |
| Bản tối | Chỉ có cửa sổ cuộc gọi, chưa có khung chat |
| Thông báo, tin trả lời, cảm xúc, file | Không có |
| Chữ tiếng Việt trong app | Chưa thấy ảnh |

Ảnh trên Store không ghi ngày chụp. WhatsApp hay đổi giao diện dần theo từng máy, nên bản bạn thấy có thể khác đôi chút. Ảnh mẫu không đưa vào repo.

## 3. Bố cục

```
┌──────────────────────────────────────────────────────────┐
│ (W) WhatsApp                                      _  □  x │
├───┬─────────────────────┬────────────────────────────────┤
│ ▣ │ Đoạn chat     [+] ⋮ │ (o) Khánh Linh     📹 📞 | 🔍 ⋮ │
│ 📞│ (🔍 Tìm kiếm       )│────────────────────────────────│
│ ◎ │ (Tất cả)(Chưa đọc)..│ (nền be có hình vẽ mờ)         │
│ 💬│ (o) Linh      14:05 │ [trắng: tin của họ  14:02]     │
│ 👥│     ✓✓ Oke          │    [xanh lá nhạt: tin tôi ✓✓]  │
│   │ (o) Team      13:20 │                                │
│ ⚙ │     Huy: ...    (2) │                                │
│(o)│                     │ ( +  ☺  Nhập tin nhắn     ➤ )  │
└───┴─────────────────────┴────────────────────────────────┘
```

- **Thanh bên** hẹp, chỉ có icon; số chưa đọc nằm trên icon đầu. Bánh răng ở dưới mở Cài đặt, ảnh của mình ở dưới cùng.
- **Danh sách**: ô tìm bo tròn; bốn nút lọc hình viên thuốc, nút đang chọn màu xanh nhạt. Chat chưa đọc có giờ và số màu xanh lá. Chat ghim có hình ghim.
- **Khung chat**: nền be có hình vẽ mờ. Tin của mình bên phải, màu xanh lá nhạt; tin người khác màu trắng. Bong bóng đầu nhóm tin có đuôi nhỏ. Giờ nằm trong góc bong bóng. Trong nhóm có ảnh và tên người gửi, mỗi người một màu.
- **Ô nhập**: một thanh trắng bo tròn. Khi chưa gõ là hình micro, khi đã gõ thành nút gửi.
- **Màu** lấy mẫu từ ảnh: thanh bên `#F6F5F3`, nút lọc `#DCFED9`, bong bóng của mình khoảng `#DFFFDC`, dòng đang chọn `#F6F4F5`. Bản tối là nháp, chỉnh theo ảnh của người dùng.

Dựng từ gói `teams` (thanh bên, danh sách, nút lọc) và `telegram` (giờ và dấu tích trong bong bóng, nền có hình).

## 4. Chỗ phải khác WhatsApp thật

| Chỗ khác | Lý do |
|---|---|
| Bỏ vòng tròn nhiều màu ở thanh bên | Đó là biểu tượng trợ lý AI của công ty sở hữu mạng nguồn, để lại là lộ |
| Không có hai dấu tích xám | App chỉ biết "đã gửi" và "đã xem", không biết "đã tới máy". Đã gửi: một dấu xám; đã xem: hai dấu xanh |
| Dưới tên nhóm ghi số thành viên | App chưa có danh sách tên thành viên |
| Nút "Yêu thích" đổi thành "Cá nhân" | App không có mục yêu thích |
| Ô nhập có tên người nhận | Giữ như Lark, để khó gửi nhầm |
| Tin lỗi có thêm chữ | "Chưa gửi được" và "Chưa rõ đã gửi hay chưa" phải đọc được ngay |

**Rủi ro cần biết:** WhatsApp cùng công ty với hai mạng nguồn. Giao diện không hiện tên công ty, nhưng người biết điều này có thể liên tưởng, nhiều hơn so với Lark hay Slack.

## 5. Hình tự làm

- Icon, `app.ico` và hình nền: tự vẽ lại, không chép hình của WhatsApp. Hình nền dùng các nét đơn giản (tách trà, lá, ngôi sao, máy ảnh), nên sẽ gần giống chứ không trùng.
- Hình nền là ảnh có sẵn trong gói, một cho sáng và một cho tối.

## 6. Việc ngoài thư mục `themes/`

Giống khi thêm Lark: thêm `whatsapp` vào `ThemeTests`, `ControlTests`, `ShellTests`, danh sách kiểm tra trong `build-installer.ps1`, README, CLAUDE.md và bản thiết kế chính.

## 7. Thứ tự làm

1. Khung cửa sổ, thanh bên, danh sách chat.
2. Khung chat, bong bóng, hình nền, ô nhập, thông báo.
3. Bản tối.
4. Chụp ảnh kiểm tra, chạy `verify.ps1`, đưa người dùng xem.

## 8. Cần từ người dùng

Không bắt buộc, có thể làm ngay bản sáng. Nên có, **che tên và nội dung thật** trước khi gửi:

- Khung chat bản tối trên Windows.
- Một thông báo tin mới.
- Một ảnh app đang để tiếng Việt, để dùng đúng chữ.

Không có thì bản tối, thông báo và chữ là phần đoán, và sẽ được ghi rõ khi giao.

## 9. Kiểm tra

Chụp bằng `--shot` với dữ liệu giả, sáng và tối:

- Chat riêng, nhóm, chat trống, tên dài, tin rất dài, emoji, ảnh dọc và ngang, 128 tin chưa đọc.
- Giờ và dấu tích không đè lên chữ khi tin dài đúng một dòng, và đọc được khi nằm trên ảnh.
- Cửa sổ 720x480 và 1100x720, tỉ lệ 100% và 150%.
- Tin gửi lỗi, tin chưa rõ kết quả, thông báo, bảng Cài đặt.
- Cuộn lên tải tin cũ không bị nhảy (`--up`); hình nền không trôi theo tin.
- Rà ảnh: không có tên hay logo của mạng nguồn.

Xong khi `verify.ps1` đạt và người dùng đã xem ảnh.
