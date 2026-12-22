# Bảo mật và quyền riêng tư

- Không yêu cầu, nhận hay lưu mật khẩu Facebook/Instagram.
- Người dùng tự đăng nhập trong cửa sổ WebView2. Chỉ đọc cookie mà bộ kết nối yêu cầu; không chèn script vào trang, không tự điền, không tự bấm.
- Khóa của kho dữ liệu: mã hóa bằng DPAPI (CurrentUser), lưu trong `%AppData%\Teleinsta\secrets\`. Khóa, cookie và mã PIN chỉ đi qua stdin, không đưa vào dòng lệnh, code, log, test, ảnh chụp hay commit.
- Phiên và tin nhắn chỉ lưu trong kho đã mã hóa của `connector/`.
- Không ghi nội dung tin nhắn, tên người hoặc ID chat vào log.
- Dữ liệu giả phải là tên và nội dung bịa. Không chép chat thật vào repo.
- Chỉ `teleinsta-link` và cửa sổ đăng nhập được ra mạng, và chỉ tới máy chủ của mạng nhắn tin. Không thêm analytics hay telemetry.
- Tệp nhận được: chỉ ảnh và video được mở thẳng. Loại khác phải qua hộp thoại lưu và được gắn dấu "tải từ mạng" của Windows. Không tự chạy tệp nào.
- Không viết tính năng gửi hàng loạt hoặc tự động nhắn tin.
