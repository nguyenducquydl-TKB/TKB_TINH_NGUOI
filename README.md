# TKB Tình Người · Web 3.2.1

Giáo viên đăng nhập bằng Google để xin đổi tiết trên thời khóa biểu do trường nhập. Worker tìm phương án, kiểm tra giờ đã xin và tác động lên đồng nghiệp. Người phụ trách có thể duyệt đề xuất và xuất Excel để thực hiện trên lịch của trường.

## Đưa lên mạng bằng máy Windows đang có

Cấu hình này chạy Web, Worker và Caddy trên một máy Windows x64. Cơ sở dữ liệu SQLite, tệp nhà trường và khóa phiên nằm trên ổ đĩa của máy. Máy phải có điện, có Internet và thức khi giáo viên dùng app. Cách này không cần thuê hosting. Kết nối Internet phải cho phép truy cập từ ngoài tới máy chủ.

1. Đăng ký một tên miễn phí ở Duck DNS. Trỏ tên đã đăng ký về IP công cộng của đường truyền và cấu hình cập nhật IP trên router hoặc theo hướng dẫn của Duck DNS. Chuyển tiếp TCP 80 và 443 tới máy Windows chạy app và cho Caddy nhận kết nối trên hai cổng này. Nếu nhà mạng dùng CGNAT và không cung cấp đường vào, cần chọn một đường truyền cho phép kết nối đến. [Duck DNS](https://www.duckdns.org/why.jsp) · [Cách cập nhật IP](https://www.duckdns.org/install.jsp) · [Điều kiện cấp HTTPS của Caddy](https://caddyserver.com/docs/automatic-https)
2. Trong Google Auth Platform, chọn đối tượng External nếu cần dùng các Gmail cá nhân. Tạo OAuth client loại **Web application**. Đăng ký chính xác URI `https://TEN-MIEN-CUA-BAN/signin-google`. Đặt trạng thái ứng dụng **In production** cho người dùng thật và hoàn thành yêu cầu xác minh tên miền hoặc thương hiệu nếu Console yêu cầu. Ứng dụng chỉ xin openid, profile và email. [Tạo OAuth Web và khai báo redirect URI](https://developers.google.com/identity/openid-connect/openid-connect)
3. Giải nén gói Web cho Windows. Mở **CAU-HINH.cmd**, nhập tên miền, Client ID và Client Secret ngay trên máy chủ. Secret được Windows mã hóa cho tài khoản đang cấu hình. Nếu lấy mã nguồn từ GitHub, có thể tạo gói bằng lệnh bên dưới với .NET 10 SDK.
4. Mở **CHAY-WEB.cmd** bằng cùng tài khoản Windows. Caddy nhận HTTPS tại tên miền đã đăng ký, Web lắng nghe trên loopback và Worker chạy riêng. Ứng dụng bắt đầu với danh sách giáo viên trống. Mở URL từ mạng khác để kiểm tra chứng chỉ và đường truyền.
5. Đăng nhập lần đầu bằng **nguyenducquydl@gmail.com**, mở **Cấp quyền Gmail** và thêm một giáo viên. Quản trị viên nhập tệp Excel thực của trường, xác nhận ánh xạ và quy tắc. Giáo viên đăng nhập bằng đúng Gmail đã thêm, mở **Bàn làm việc** và gửi nguyện vọng.

```powershell
.\deploy\windows\Build.ps1 -Output C:\TKB\ban-web-moi
```

## Quyền và phản hồi

Google xác minh danh tính. Chủ sở hữu quyết định Gmail nào được vào trường. Mỗi quyền gắn với định danh tài khoản của Google. Thu hồi Gmail sẽ vô hiệu các phiên còn mở. Sau khi được cấp lại, giáo viên phải đăng nhập lại. Các giáo viên được mời có thể xem và tìm đổi trên lịch chung của trường. Chức năng nhập lịch và quản lý Gmail thuộc quản trị viên.

Trang đăng nhập có liên kết để gửi Gmail xin cấp quyền. Trong **Hướng dẫn**, giáo viên có thể gửi mô tả lỗi riêng cho quản trị viên qua ứng dụng thư của mình. Trong mỗi lượt tìm còn có **Góp ý về kết quả**. Lịch, ảnh chụp chứa danh sách giáo viên và tệp xuất cần được gửi qua kênh riêng của trường.

## Vận hành

Khi cập nhật chương trình, giữ nguyên tài khoản Windows, tên miền và thư mục `%LOCALAPPDATA%\TKB-Tinh-Nguoi-Web`. Trước khi sao lưu, dừng cửa sổ chạy và chờ Web cùng Worker thoát. Sao lưu cả thư mục dữ liệu vào nơi riêng của trường. Khi chuyển sang máy hoặc tài khoản Windows khác, nhập lại cấu hình Google và kiểm tra khả năng giải mã dữ liệu cùng khóa phiên trước khi đưa bản khôi phục vào sử dụng. Nhật ký nằm trong thư mục `logs`. Có thể dùng Task Scheduler chạy `Start-Tkb.ps1` bằng tài khoản đã cấu hình khi máy khởi động.

```powershell
dotnet run -c Release --project tests/GmailAccess
```
