# Teleinsta: bản thiết kế

Ngày: 2026-12-22. Trạng thái: đang dùng làm cơ sở. Người dùng đã yêu cầu dựng nền dự án (2026-12-22), chưa góp ý từng mục.
Mục ghi *(đề xuất)* là do Claude chọn, chưa được người dùng xác nhận.

## 1. Mục đích

App Windows cá nhân để nhắn tin Messenger và Instagram. Người đứng cạnh nhìn vào màn hình phải tưởng đó là Zalo, Telegram, Slack hoặc Microsoft Teams.

### Mục tiêu
- Nhắn tin Messenger và Instagram cá nhân trong cùng một app; mỗi lúc chỉ hiện một mạng, chuyển trong Cài đặt.
- Giao diện giống Zalo, Telegram, Slack hoặc Microsoft Teams, đổi được khi app đang chạy.
- Thêm mạng nhắn tin mới (Threads, ...) mà không sửa lõi hay giao diện.
- Thêm giao diện mới (Viber, ...) mà không sửa phần nhắn tin.
- App native, nhẹ, dễ cài ở máy khác.

### Không làm
- Gọi thoại, gọi video, đăng story, lướt feed.
- Bản điện thoại, macOS.
- Kết nối tới Zalo hay Telegram thật.
- Gửi tin hàng loạt hoặc tự động (tăng nguy cơ bị khóa tài khoản).
- Phát hành công khai: giao diện dùng tên và icon giống app khác.
- Qua mặt người kiểm tra kỹ máy (Task Manager, danh sách app đã cài).

### Coi như thất bại nếu
- Logo, nhãn hoặc chữ "Instagram"/"Messenger"/"Facebook" tự hiện ra ở màn hình chat, taskbar hay thông báo.
- Gửi nhầm người hoặc nhầm mạng vì giao diện giấu nguồn chat.

## 2. Các cách đã cân nhắc

**Giao diện**
- A. Chỉ đổi màu, icon: nhanh, nhưng bố cục giống nhau nên dễ lộ.
- **B. Mỗi giao diện là một gói, chung phần lõi: đã chọn.** Giống thật và dễ mở rộng.
- C. Mỗi giao diện một app: tính năng nào cũng phải sửa nhiều nơi.

**Công nghệ**
- Electron: dựng giao diện nhanh nhưng nặng; người dùng muốn native.
- **C# + WPF: chọn theo đề xuất**, sau khi người dùng yêu cầu native và dễ cài.
- Qt/QML: tốt nhưng code và đóng gói phức tạp hơn.
- WinUI 3: mang nặng phong cách Windows 11.

**Kết nối**
- Beeper Desktop API: chọn lúc đầu, đã bỏ vì máy nào cũng phải cài thêm Beeper.
- mautrix + server Matrix: phải tự vận hành server, trái với yêu cầu dễ cài.
- **Bộ kết nối riêng đi kèm app: đã chọn (2026-12-22).** Dùng thư viện mautrix-meta nhưng không cần server. Đổi lại: không chính thức, có thể hỏng khi Meta thay đổi, tài khoản có thể bị yêu cầu xác minh hoặc tạm khóa.

## 3. Kiến trúc

```
Gói giao diện (XAML) → ViewModel → Lõi chat → IChatProvider
                                               ├─ FakeProvider   (dữ liệu giả)
                                               └─ LinkProvider ⇄ teleinsta-link.exe (stdin/stdout) → mạng nhắn tin
```

- **IChatProvider**: liệt kê chat, tải tin nhắn, gửi, trả lời, reaction, đánh dấu đã đọc, tải lên/xuống file, luồng sự kiện realtime.
- **CompositeProvider**: gộp nhiều bộ kết nối thành một danh sách. Mạng là dữ liệu do bộ kết nối khai báo, không phải danh sách cố định.
- **Mỗi lúc chỉ dùng một mạng (người dùng chọn, 2026-12-22).** `LinkProvider.SetOnly` lọc mọi chat và tin của mạng khác. Mạng kia vẫn đăng nhập và lưu tin, nhưng không hiện, không báo. Chuyển ở Cài đặt, mục Kết nối tài khoản.
- **teleinsta-link**: chương trình Go trong `connector/`, chạy ngầm cùng app và tự tắt theo app. Tách riêng vì thư viện gốc viết bằng Go và có giấy phép AGPL. Thêm mạng: thêm một mục trong `networks.go`.
- **Lõi chat**: chỉ dùng kiểu dữ liệu riêng (`Chat`, `Message`, `Attachment`), không biết gì về bộ kết nối hay giao diện.
- **ViewModel**: dữ liệu và lệnh mà mọi giao diện dùng chung. Đây là "hợp đồng" với gói giao diện và có số phiên bản.

## 4. Gói giao diện

```
themes/<id>/
  theme.json     id, tên, phiên bản hợp đồng, tiêu đề cửa sổ, icon, kiểu thông báo
  Layout.xaml    bố cục, danh sách chat, bong bóng, ô nhập
  Colors.xaml    màu sáng và tối
  Strings.xaml   chữ hiển thị
  assets/        icon, hình nền
```

- App quét thư mục lúc mở và khi bấm "Tải lại giao diện". Gói hợp lệ tự hiện trong menu.
- Gói chỉ có XAML và tài nguyên, dùng binding/command, không có code-behind.
- Đổi giao diện không làm mất chat đang mở hay nội dung đang gõ.
- Gói lỗi hoặc sai phiên bản: bỏ qua, báo lý do trong Cài đặt, giữ giao diện hiện tại.
- Gói có sẵn nằm cạnh app; gói tự thêm nằm trong `%AppData%\Teleinsta\themes`, không mất khi cập nhật.
- XAML có thể chạy code, nên chỉ dùng gói tự làm hoặc tin tưởng.

- `language` trong `theme.json` (`vi` hoặc `en`, mặc định `vi`) chọn ngôn ngữ cho các chữ do app tạo ra, như "Hôm nay".
- Đổi giao diện thì bộ lọc danh sách trở về "tất cả", vì giao diện mới có thể không có nút lọc.

Có sáu gói: `zalo`, `telegram`, `slack`, `teams`, `lark`, `whatsapp`. Kế hoạch riêng: [Slack và Teams](2026-12-22-slack-teams-themes.md), [Lark và Viber](2026-12-22-lark-viber-themes.md), [WhatsApp](2026-12-22-whatsapp-theme.md); Viber chờ ảnh mẫu.

## 5. Những chỗ dễ lộ

- Tiêu đề cửa sổ, icon taskbar và khay hệ thống đổi theo giao diện.
- File chương trình, lối tắt và bộ cài dùng icon riêng của app (`src/Teleinsta.App/Assets/`), do người dùng chọn (2026-12-22). Icon này gợi tới mạng nguồn: đây là ngoại lệ đã biết. Nó cũng hiện ở đầu bảng Cài đặt theo ý người dùng (2026-12-22), không hiện ở chỗ nào khác trong app.
- Chữ "Tác giả" ở cuối bảng Cài đặt mở trang cá nhân của tác giả bằng trình duyệt, theo ý người dùng (2026-12-22). Trang đó thuộc mạng nguồn, nên app chỉ hiện chữ, không hiện địa chỉ; bấm vào thì trình duyệt sẽ lộ.
- Thông báo là cửa sổ nhỏ do app tự vẽ theo giao diện, vì thông báo Windows gắn với danh tính app đã cài.
- Nguồn chat chỉ hiện khi rê chuột vào tên. *(đề xuất)*
- Reels và story được chia sẻ hiện thành thẻ chung, không logo, không tự hiện tên miền.
- Shortcut và bộ cài tên là "Tin nhắn". *(đề xuất)*
- Màn hình kết nối và màn đăng nhập hiện tên và logo của mạng khi chưa đăng nhập.
- Màn hình kết nối và cửa sổ đăng nhập hiện trang web thật của mạng, nên chỉ mở khi không có ai nhìn. Đây là ngoại lệ đã biết.

## 6. Tính năng bản đầu

- Danh sách chat, số chưa đọc, tìm kiếm chat.
- Chat riêng và nhóm; tải thêm tin cũ khi cuộn.
- Gửi/nhận chữ, emoji, ảnh, file; nghe voice nhận được.
- Trả lời, reaction, đánh dấu đã đọc.
- Thông báo, chạy nền ở khay hệ thống, sáng/tối.
- Ctrl+Alt+H ẩn hoặc hiện mọi cửa sổ; đã ẩn bằng phím thì không hiện thông báo. *(đề xuất)*
- Nút đóng chỉ thu app về khay hệ thống. Thoát hẳn từ menu của biểu tượng ở khay.
- Ảnh đại diện của người và nhóm; lưu ảnh và file về máy.

Để sau: gửi voice, sửa/thu hồi tin, sticker, giao diện Viber.

## 7. Kết nối và xử lý lỗi

**Đăng nhập**
- Chưa kết nối tài khoản nào (lần đầu mở, hoặc vừa ngắt tài khoản cuối): app chỉ hiện màn đăng nhập với tên và logo các mạng, không hiện dữ liệu giả. Kết nối xong thì vào giao diện chat.
- Người dùng tự đăng nhập trên trang thật trong cửa sổ WebView2, kể cả mã 2 lớp và captcha. App không đọc hay lưu mật khẩu.
- App chỉ lấy các cookie phiên mà bộ kết nối yêu cầu, sau khi đăng nhập xong. Dữ liệu trình duyệt của cửa sổ này bị xóa ngay sau đó.
- Mã PIN khôi phục lịch sử mã hóa (nếu có) do người dùng tự nhập, có thể bỏ qua, không được lưu.
- Tài khoản sẽ thấy thêm một thiết bị đăng nhập.

**Lưu trên máy**
- Phiên, khóa mã hóa và tin nhắn nằm trong kho SQLite mã hóa toàn bộ. Khóa ngẫu nhiên do app tạo, được DPAPI bảo vệ và đưa cho bộ kết nối qua stdin.
- Ảnh đã xem lưu thành file thường, chưa mã hóa. Mỗi mạng có thư mục ảnh riêng. Ngắt kết nối sẽ xóa phiên, tin và ảnh của riêng mạng đó.

**Nhận tin**
- Bộ kết nối tự nối lại, tải phần bị lỡ và khử trùng tin. Nếu nó tắt đột ngột, app chạy lại có giãn cách.
- Mở chat chỉ xóa số chưa đọc trên máy này. Người kia **không** thấy "đã xem". Bộ kết nối có thể tự báo "đã nhận".
- Mở chat có ít tin thì tải thêm tin cũ ở phía sau; tin về muộn vẫn được hiện. Tin cũ của chat mã hóa cần mã PIN: nếu bỏ qua lúc đăng nhập, khôi phục sau ở Cài đặt, mục Kết nối tài khoản, hoặc bấm Khôi phục trên thông báo khi mở một chat trống.
- Tin của mình hiện "đã xem" khi mạng báo người kia đã đọc tới đó, hoặc khi người kia nhắn lại sau đó. Trong nhóm: chỉ cần một người đã đọc.
- Lỗi được báo bằng chữ trung tính, không nhắc tên mạng ngoài màn hình kết nối.

**Gửi tin**
- Mỗi lần bấm gửi chỉ gọi mạng một lần. Kết quả là đã gửi, chắc chắn chưa gửi (kèm lý do, chữ trở lại ô nhập), hoặc chưa rõ. Không tự gửi lại.
- Kết quả đến muộn vẫn sửa lại trạng thái đang hiện.
- Mất kết nối thì từ chối ngay, không xếp hàng chờ gửi sau.
- Trả lời, thả và gỡ cảm xúc, ảnh, video, file (tối đa 100 MB, mạng có thể cho ít hơn).

**Đăng nhập Instagram bằng Facebook:** cửa sổ đăng nhập cho phép trang mở cửa sổ con, với cùng giới hạn bảo vệ.

**Tệp nhận được:** ảnh tự tải; voice, video và file chỉ tải khi bấm. Chỉ ảnh và video mở thẳng, loại khác phải lưu ra.

**Chưa kiểm chứng:** gửi và nhận tin với tài khoản thật.

## 8. Cài ở máy khác

- Một file `Setup.exe`, kèm sẵn .NET, cài cho riêng người dùng nên không cần quyền admin.
- Máy đích không cần cài .NET hay công cụ lập trình.
- Mỗi máy chỉ cần cài app rồi đăng nhập Messenger/Insta một lần. Cửa sổ đăng nhập dùng WebView2, có sẵn trên Windows 11; bộ cài báo cho người dùng nếu máy thiếu.
- Bộ kết nối theo giấy phép AGPL nên mã nguồn của nó đi kèm trong bộ cài (`connector/source.zip`).
- Cập nhật bằng cách chạy bộ cài mới; giữ nguyên cài đặt và gói giao diện.
- Bộ cài chưa ký số nên Windows SmartScreen có thể cảnh báo.
- Hỗ trợ Windows 10/11 64-bit. *(đề xuất)*

## 9. Thứ tự làm

1. Lõi, FakeProvider, bộ nạp giao diện, gói Telegram và Zalo. **Dừng để người dùng xem và chỉnh.**
2. Bộ kết nối và cửa sổ đăng nhập, theo thứ tự: chỉ nhận tin → người dùng tự đăng nhập và thử, nên dùng tài khoản phụ → gửi tin khi nhận đã ổn định.
3. Thông báo, khay hệ thống, phím tắt ẩn nhanh.
4. Bộ cài, thử trên máy hoặc Windows sạch.

Máy phát triển cần .NET SDK và Go. Bộ cài dùng trình biên dịch có sẵn của Windows.

## 10. Kiểm thử

- Lõi và bộ nạp giao diện: test tự động, gồm gói lỗi và gói sai phiên bản.
- Bộ kết nối: test bằng một mạng giả chạy qua đúng khung thật, gồm tin trùng, tin cũ, thu hồi, khởi động lại, sai khóa, ngắt kết nối. Không test tự động nào dùng tài khoản thật.
- LinkProvider: test với tiến trình giả, gồm tiến trình tắt đột ngột.
- Mỗi giao diện: chụp màn hình với dữ liệu giả, so với app thật, và rà các chữ hoặc logo làm lộ nguồn.
- Đạt yêu cầu mở rộng khi chép một thư mục giao diện thử vào là app nhận, không phải build lại.

## 11. Để người làm quyết định

Phiên bản .NET còn được hỗ trợ dài hạn, thư viện MVVM, công cụ tạo bộ cài, cấu trúc project và chi tiết ảo hóa danh sách tin nhắn.
