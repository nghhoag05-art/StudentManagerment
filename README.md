# Cổng học vụ nội bộ Campus

Ứng dụng ASP.NET Core MVC (.NET 10), Razor và SQLite cho quản lý đào tạo nội bộ gồm 3 vai trò hệ thống: **Admin** (phòng đào tạo/học vụ), **Instructor** (giảng viên) và **Student** (sinh viên).

---

## 1. Chạy bản thử nghiệm

Yêu cầu **.NET 10 SDK**. Chạy từ thư mục có `StudentManagerment.csproj`.

```powershell
dotnet run --launch-profile demo
```

Mở `http://localhost:5000/Account/Login` rồi vào **Học vụ** để xem lớp, thời khóa biểu, điểm danh và điểm mẫu. Profile `demo` dùng file SQLite riêng `student-management.demo.db`. Profile `http` dùng `student-management.db` và chạy migration khi khởi động.

Các tài khoản dưới đây dùng chung mật khẩu `CampusDemo@123`.

| Vai trò | Tài khoản | Gmail liên kết | Nội dung thử |
| --- | --- | --- | --- |
| Admin | `admin@demo.campus.test` | — | Quản lý lớp, lịch, giảng viên, cài đặt Gmail SMTP |
| Giảng viên | `minhanh@demo.campus.test` / `manh.hoang@campus.edu.vn` | `hoangducmanh.gv@gmail.com` | Xem lịch và lớp đứng tên, điểm danh, nhập điểm |
| Sinh viên | `thuha@demo.campus.test` / `quan.nm2601@campus.edu.vn` | `nguyenminhquan2601@gmail.com` | Xem lớp, lịch, điểm, liên kết Gmail & quên mật khẩu |
| Sinh viên chưa xếp lớp | `minhchau@demo.campus.test` | — | Kiểm tra trạng thái chưa được xếp lớp |

Ngoài bộ dữ liệu tối giản `@demo.campus.test`, môi trường Development tự động khởi tạo thêm bộ dữ liệu mở rộng gồm **6 giảng viên** (`GV-CNTT01`..`GV-NN01`), **14 sinh viên** (`SV2601`..`SV2614`), **6 môn học** (`SE201`, `DB202`, `AI301`, `SEC302`, `BUS205`, `ENG201`), lịch học, điểm danh, điểm số, lịch thi và yêu cầu học vụ mẫu (mật khẩu chung `CampusDemo@123`).

### Liên kết Gmail, kiểm tra Gmail chính xác & Quên mật khẩu

- **Liên kết & xác thực Gmail (`/Account/Profile#gmail`)**: Mỗi người dùng có thể gắn địa chỉ Gmail cá nhân (`@gmail.com`), nhận mã OTP 6 chữ số (hết hạn sau 10 phút) để xác thực quyền sở hữu Gmail.
- **Kiểm tra thông tin Gmail (`/Account/CheckGmail`)**: Kiểm tra quy tắc cú pháp Gmail chuẩn Google (6–30 ký tự, không dấu chấm liên tiếp, tên miền `@gmail.com`), kiểm tra DNS máy chủ `smtp.gmail.com`, và đối chiếu chính xác Gmail với tài khoản Campus.
- **Quên mật khẩu (`/Account/ForgotPassword` → `/Account/ResetPassword`)**: Gửi mã OTP 6 chữ số về Gmail đã liên kết để đặt lại mật khẩu và tự động vô hiệu hóa các token cũ.
- **Cấu hình Gmail SMTP thật (`/Settings/Gmail` — dành cho Admin)**: Nhập địa chỉ Gmail gửi đi và **Google App Password 16 ký tự** (được mã hóa bằng Data Protection) để gửi email thật qua `smtp.gmail.com:587`. Khi chưa bật SMTP ở môi trường Development, hệ thống hiển thị mã OTP thử nghiệm (Dev Preview) để kiểm thử đầy đủ toàn bộ luồng.

Dữ liệu mẫu được thêm một lần cho mỗi DB trong Development. Đặt `DemoData__Enabled=false` trước khi khởi động Development nếu cần bỏ qua bước nạp mẫu.

---

## 2. Tài khoản, phân quyền & bảo mật

- **Cổng nội bộ — không cho tự đăng ký công khai**: `/Account/Register` và `POST /api/auth/register` bị chặn (`404`).
- **Tài khoản Admin mặc định** (tự tạo khi khởi động nếu chưa tồn tại):
  - Email: `admin@gmail.com`
  - Mật khẩu ban đầu: `123456`
  - Có thể ghi đè qua biến môi trường `BootstrapAdmin__Email` và `BootstrapAdmin__Password` trước lần chạy đầu.
- **Tạo hồ sơ đồng bộ với tài khoản**: Khi Admin tạo **Sinh viên** (`/Students`, `POST /api/students`) hoặc **Giảng viên** (`/Instructors`, `POST /api/instructors`), `ProfileProvisioner` tạo cả hồ sơ và `UserAccount` trong cùng một transaction, gắn cờ `MustChangePassword = true`. Ở lần đăng nhập đầu tiên, người dùng bắt buộc đổi mật khẩu tại `/Password/Change` (hoặc `POST /api/account/password`).
- **Role hệ thống**: `Admin`, `Instructor`, `Student`. `Course` là danh mục môn học (mã, tên, tín chỉ, mô tả), không phải Role.
- **JWT & ProtectedRoute**:
  - MVC lưu JWT trong cookie `HttpOnly` (`Campus.Jwt`), không lưu token trong `localStorage`.
  - REST API dùng header `Authorization: Bearer <token>`, trả `401` khi chưa xác thực và `403` khi thiếu quyền hoặc truy cập ngoài phạm vi dữ liệu.
  - Khóa tài khoản, đổi mật khẩu hoặc đổi vai trò sẽ thay đổi `TokenVersion` và làm vô hiệu hóa token cũ ngay lập tức.

---

## 3. Luồng nghiệp vụ đào tạo đầy đủ

```text
Tạo hồ sơ & cấp tài khoản (Admin: /Students, /Instructors)
  → Tạo học kỳ và môn học (/Courses, /Academic)
  → Mở Lớp học phần & phân công Giảng viên (/Academic → section)
  → Xếp lịch học hàng tuần & lịch thi (/Academic → schedule, exam)
      • Tự động kiểm tra trùng phòng học, trùng giảng viên và trùng lịch sinh viên
      • Sinh các buổi học cụ thể (ClassSession) theo lịch
  → Xếp sinh viên vào lớp học phần (/Academic → enroll)
      • Kiểm tra lớp đang mở, học kỳ chưa đóng, sĩ số tối đa, trùng ghi danh và trùng lịch học
  → Giảng viên điểm danh theo buổi học (/Academic → attendance)
      • 4 trạng thái: Present (Có mặt), Late (Muộn), Absent (Vắng), Excused (Có phép)
      • Chỉ điểm danh sinh viên đã ghi danh trong lớp mình phụ trách; sửa lại bắt buộc có lý do
  → Giảng viên tạo đầu điểm có trọng số, nhập điểm & gửi duyệt (/Academic → assessment, grade, submit)
      • Kiểm tra tổng trọng số = 100% trước khi gửi duyệt
  → Admin duyệt công bố kết quả (/Academic → publish)
      • Sinh viên chỉ xem được điểm sau khi công bố; mọi đính chính sau khi gửi/công bố phải có lý do
  → Yêu cầu học vụ & báo cáo (/Academic → request, reply, approve, reject, #bao-cao)
      • Sinh viên gửi yêu cầu ghi danh ngoại lệ, điều chỉnh điểm danh (theo hạn cấu hình), kiểm tra điểm
      • Giảng viên phản hồi hoặc gửi yêu cầu điều chỉnh/hủy buổi học
      • Admin phê duyệt/từ chối, hủy/khôi phục buổi học, khóa lớp, kết thúc học kỳ và xem báo cáo + nhật ký thay đổi
```

---

## 4. Cấu hình quy định hệ thống

- Thời hạn gửi yêu cầu điều chỉnh điểm danh mặc định đặt trong `appsettings.json` (`Academic:AttendanceRequestDays`, mặc định `14` ngày) và có thể thay đổi trực tiếp trên giao diện Admin tại `/Academic` (lưu trong bảng `PortalSetting`).
- Với môi trường production, cấu hình `Jwt__Key` (tối thiểu 32 byte), HTTPS và `DataProtection__KeysPath` ngoài thư mục `wwwroot`.

---

## 5. REST API chính

- `POST /api/auth/login` — trả `{ accessToken, tokenType, expiresAt, user }`
- `GET /api/auth/me` — thông tin tài khoản hiện tại
- `POST /api/account/password` — đổi mật khẩu (gỡ cờ `MustChangePassword`)
- `GET /api/academic` — lấy dữ liệu học vụ trong phạm vi vai trò và bộ lọc (`week`, `term`, `section`, `course`, `instructor`, `student`, `status`)
- `POST /api/academic` — thực hiện thao tác học vụ (`term`, `section`, `enroll`, `capacity`, `schedule`, `exam`, `attendance`, `assessment`, `grade`, `submit`, `publish`, `request`, `reply`, `approve`, `reject`, `cancel_session`, `lock`, `unlock`, `close`, `setting`)
- `/api/students`, `/api/instructors`, `/api/courses`, `/api/admin/users`, `/api/admin/roles`
