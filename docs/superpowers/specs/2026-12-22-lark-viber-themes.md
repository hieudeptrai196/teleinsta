# Giao diện Lark và Viber: kế hoạch

Ngày: 2026-12-22. Trạng thái: đã duyệt. Lark đã dựng, chờ người dùng xem ảnh. Viber chưa làm, chờ ảnh mẫu.
Bổ sung cho [bản thiết kế chính](2026-12-22-teleinsta-design.md), mục 4.

## 1. Kết quả cần đạt

- Có thêm `themes/lark/` và `themes/viber/`, chọn được trong Cài đặt, có sáng và tối, chữ tiếng Việt.
- Mọi tính năng đang có vẫn dùng được: tìm, gửi, trả lời, cảm xúc, ảnh, file, voice, tải tin cũ, thông báo.
- Bốn giao diện cũ không đổi.
- Không sửa phần lõi. Nếu khi dựng thấy thiếu dữ liệu thì dừng lại hỏi.

Không làm: họp, lịch, tài liệu, cuộc gọi, nhãn dán. Các nút đó chỉ là hình.

## 2. Ảnh mẫu đang có

| | Bản sáng | Bản tối | Tiếng Việt |
|---|---|---|---|
| Lark | Đủ: danh sách, chat riêng, nhóm, ô nhập (trang trợ giúp, bản Mac) | Chỉ có thanh bên và màn hình cài đặt | Có, theo trang trợ giúp |
| Viber | **Không có ảnh bản hiện nay**, chỉ có ảnh quảng cáo đời cũ | Không có | Có, theo các bài hướng dẫn |

Nguồn Lark: [Messenger](https://www.larksuite.com/hc/en-US/articles/191742533872-get-started-with-messenger), [sáng và tối](https://www.larksuite.com/hc/en-US/articles/360048488510-change-appearance-and-themes), [ngôn ngữ](https://www.larksuite.com/hc/en-US/articles/360047181913-change-the-display-language).

Ảnh mẫu không đưa vào repo.

## 3. Lark

```
┌───────────────────────────────────────────────────────────┐
│ (nền xanh xám nhạt)                                  _ □ x │
│ (tôi)    (+) ┌──────────────┬────────────────────────────┐ │
│ [Tìm kiếm  ] │ ≡ Trò chuyện │ (o) Khánh Linh     🔍 📹 ⋯  │ │
│ ▣ Tin nhắn   │ (o) Linh     │ [Trò chuyện] Tài liệu  +    │ │
│   Cuộc họp   │   Oke  14:05 │────────────────────────────│ │
│   Lịch       │ (o) Team  T2 │ (o) [xám: tin của họ]       │ │
│   Tài liệu   │   Huy: ...   │      [xanh nhạt: tin tôi] ✓ │ │
│   Danh bạ    │              │                            │ │
│   Thêm       │              │ [Nhắn cho Linh  Aa 😊 @ ➤]  │ │
│              └──────────────┴────────────────────────────┘ │
└───────────────────────────────────────────────────────────┘
```

- Thanh bên rộng, có chữ; danh sách và khung chat là hai tấm trắng bo góc nằm trên nền. Dựng từ gói `teams`.
- Danh sách: ảnh tròn, tên, giờ, dòng xem trước, số chưa đọc màu đỏ trên ảnh.
- Bong bóng: của người khác xám, của mình xanh nhạt. Tên nằm trên bong bóng trong nhóm.
- Lark cho chọn căn tin một bên hoặc hai bên. **Dùng hai bên**, tin của mình bên phải, để khó nhầm tin.
- Đã gửi là vòng tròn rỗng, đã xem là vòng tròn có dấu tích, màu xanh lá. "Chưa gửi được" và "Chưa rõ đã gửi hay chưa" hiện bằng chữ đỏ.
- Màu nháp: xanh `#3370FF`; màu còn lại lấy mẫu từ ảnh khi dựng.
- Nút mở Cài đặt: "Thêm" ở thanh bên.

### Chỗ dễ lộ
- Lark thật có mục tên **"Messenger"** và **"Threads & Topics"**. Cả hai trùng tên mạng nguồn, bộ kiểm tra cũng cấm. Mục đầu ghi "Tin nhắn", mục sau bỏ hẳn. Không nới bộ kiểm tra.
- Đây là điểm khác app thật mà người dùng Lark có thể nhận ra.

## 4. Viber

Bố cục cụ thể **để trống có chủ ý**: skill `new-theme` không cho dựng theo trí nhớ khi chưa có ảnh.

Những điều đã biết từ trang trợ giúp:
- Danh sách có dòng xem trước; chat yêu thích được ghim ở trên.
- Ảnh đại diện của mình nằm cạnh ô tìm, nút Cài đặt ở góc trên bên phải.
- Có sáng và tối. Màu nhấn là tím, khoảng `#7360F2` (nháp).

Dự kiến dựng từ gói `telegram` vì cũng là danh sách bên trái và bong bóng hai bên. Quyết định lại khi có ảnh.

## 5. Việc ngoài thư mục `themes/`

| Việc | Lý do |
|---|---|
| `ThemeTests` | Danh sách gói đang ghi cứng, thêm `lark` và `viber` |
| `ControlTests`, `ShellTests` | Icon rõ nét; bấm dòng nào mở đúng chat đó; danh sách dài không dựng thừa |
| `build-installer.ps1` | Kiểm tra bộ cài có đủ hai gói mới |
| README, CLAUDE.md, bản thiết kế chính | Ghi sáu giao diện và nguồn icon |

## 6. Thứ tự làm

1. **Lark**, đủ sáng và tối. Dừng cho người dùng xem ảnh.
2. **Nhận ảnh Viber** từ người dùng, bổ sung mục 4 rồi mới dựng.
3. **Viber**, sáng và tối. Dừng cho người dùng xem ảnh.
4. **Kiểm tra cuối** và cập nhật tài liệu.

Lark không phải chờ Viber. Nếu không có ảnh Viber thì chỉ giao Lark.

## 7. Cần từ người dùng

- **Viber (bắt buộc):** ảnh cửa sổ Viber trên Windows gồm danh sách và khung chat. Tốt nhất có cả sáng và tối, thêm một thông báo.
- **Lark (nên có):** ảnh khung chat bản tối và một ảnh trên Windows, vì ảnh mẫu đều chụp trên Mac.
- **Che tên và nội dung thật** trước khi gửi.
- Icon: mặc định tự vẽ lại như Slack và Teams.

## 8. Kiểm tra

Chụp bằng `--shot` với dữ liệu giả, sáng và tối:

- Chat riêng, nhóm, chat trống, tên dài, tin rất dài, emoji, ảnh dọc và ngang, 128 tin chưa đọc.
- Cửa sổ 720x480 và 1100x720, tỉ lệ 100% và 150%. Thanh bên của Lark rộng, nên ở cửa sổ nhỏ thu lại còn icon.
- Tin gửi lỗi, tin chưa rõ kết quả, thông báo, bảng Cài đặt với sáu thẻ giao diện.
- Cuộn lên tải tin cũ không bị nhảy (`--up`).
- Rà ảnh: không có tên hay logo của mạng nguồn.

Xong khi `verify.ps1` đạt và người dùng đã xem ảnh.
