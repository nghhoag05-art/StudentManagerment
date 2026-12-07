# PROMPT V3 Hoàn thiện cổng quản lý đào tạo theo mô hình BTEC FPT

Nâng cấp trực tiếp dự án `StudentManagerment` hiện có bằng ASP.NET Core MVC .NET 10, Razor, EF Core và SQLite. Đây là mô hình mô phỏng trong đó Admin xếp lớp theo chương trình và học kỳ, Instructor phụ trách lớp được phân công, Student xem kết quả xếp lớp của mình. Cả ba vai trò dùng chung cơ sở dữ liệu. Hoàn thiện luồng từ tài khoản đến lớp học phần trên giao diện MVC và API.

## 1. Tích hợp vào dự án hiện tại

- Đọc `Program.cs`, `AcademicAccessMiddleware`, `ProfileProvisioner`, `AuthService`, `AcademicPortalService`, `ApplicationDbContext`, `DatabaseInitializer` và `AcademicSchema` trước khi sửa. Tái sử dụng chức năng đã có và cập nhật tất cả nơi đọc, ghi dữ liệu bị ảnh hưởng.
- Giữ tên `StudyProgram`, `AcademicTerm`, `ClassSection`, `SectionEnrollment` nếu phù hợp với mã nguồn. Dùng `SectionEnrollment` làm nguồn ghi danh duy nhất và `TeachingAssignment` làm nguồn phân công duy nhất sau khi chuyển dữ liệu. Rà soát cả `Course.InstructorId`, `ClassSection.InstructorId`, bảng `Enrollments` cũ và các route tương thích. Route được giữ lại phải dùng cùng service và cùng dữ liệu.
- Viết bước nâng cấp có phiên bản và có thể chạy lại an toàn, dùng được với cả cơ sở dữ liệu mới và bản sao cơ sở dữ liệu hiện có. Giữ ID, quan hệ, tài khoản, ghi danh, lịch học, điểm danh, điểm đã công bố và yêu cầu học vụ. Đưa phân công hiện tại sang `TeachingAssignment`; giữ nguyên bản ghi lịch sử khi chuyển đổi. Thống kê bản ghi trước và sau, kiểm tra khóa ngoại và liệt kê các liên kết mơ hồ để Admin xử lý. Chỉ chuyển sang nguồn dữ liệu mới sau khi vượt qua các kiểm tra. Dùng bản sao DB khi xác minh nâng cấp.

## 2. Tài khoản và phạm vi truy cập

- Dùng một trang đăng nhập chung. Role do backend xác định. Đăng nhập API trả access token JWT ngắn hạn gồm định danh người dùng, role, hạn dùng và `TokenVersion`. Giao diện MVC dùng cookie `HttpOnly` hiện có với cấu hình bảo mật phù hợp cho HTTPS. Client API dùng Bearer. Giữ phiên khi tải lại và cấp access token mới bằng refresh token có hạn dùng. Lưu bản băm refresh token ở server, xoay vòng khi dùng và thu hồi khi đăng xuất. Xác thực trạng thái tài khoản và `TokenVersion` ở mỗi request cần đăng nhập để việc khóa tài khoản hoặc đổi role có hiệu lực ngay.
- Admin tạo Student hoặc Instructor cùng hồ sơ trong một transaction. Mỗi hồ sơ liên kết duy nhất với `UserAccount.Id`, và một tài khoản chỉ có hồ sơ của role tương ứng. Giữ chuẩn hóa email, mã sinh viên và mã giảng viên với ràng buộc duy nhất. Dùng email làm định danh đăng nhập như ứng dụng hiện tại.
- Tài khoản mới ở trạng thái `PendingActivation`. Hệ thống gửi link mời một lần, có hạn dùng, gắn với tài khoản và lưu bản băm token. Người dùng mở link, tự đặt mật khẩu, rồi tài khoản chuyển sang `Active`. Admin có thể gửi lại lời mời và làm hết hiệu lực link cũ. Dùng hộp thư giả trong Development và cấu hình gửi mail cho môi trường triển khai. Giữ cơ chế đổi mật khẩu lần đầu cho tài khoản cũ đã được cấp mật khẩu tạm. Giữ đăng ký công khai bị chặn, giới hạn số lần đăng nhập sai và chỉ cấp phiên đăng nhập đầy đủ cho tài khoản đủ điều kiện.
- Đưa người dùng tới `/admin/dashboard`, `/instructor/dashboard` hoặc `/student/dashboard` theo role. Mỗi vai trò có bảng điều khiển và điều hướng riêng bằng Razor. Áp dụng `[Authorize]`, policy hoặc `ProtectedRoute` hiện có cho controller và kiểm tra quyền trên từng bản ghi ở service. Tra hồ sơ bằng `UserId` đã xác thực. Tài khoản cũ chưa được liên kết phải qua bước đối soát khi nâng cấp hoặc do Admin xử lý.

## 3. Chương trình và lớp học phần

| Khái niệm | Quan hệ và quy tắc |
| --- | --- |
| `StudyProgram` và `ProgramCourse` | Ngành học và khung môn học theo `SemesterNo` trong chương trình. Giao diện gọi `Course` là **Môn học**. |
| `Intake` và `Cohort` | Intake là khóa tuyển sinh của một chương trình. Cohort là lớp cố định thuộc Intake. Admin gán Student vào Cohort. |
| `AcademicTerm` | Học kỳ theo lịch. Gắn Cohort và kỳ thực tế với `SemesterNo` của khung chương trình. Kỳ thực tập hoặc học ở nước ngoài có thể có danh sách lớp trống. |
| `ClassSection` | Một lớp của một Course trong một AcademicTerm. Mã lớp duy nhất trong kỳ, sức chứa dương. Lưu lớp mặc định được chọn cho từng Cohort, môn và kỳ để Admin có thể xem lại đợt xếp lớp. |
| `TeachingAssignment` | Liên kết Instructor với ClassSection. Mỗi lớp có tối đa một giảng viên chính đang được phân công. Lưu thời điểm bắt đầu, kết thúc, người thực hiện và lý do khi thay đổi. |
| `ClassSession` và phòng | Buổi học, ngày giờ và phòng. Tái sử dụng `Schedule` để sinh buổi học. Dùng danh mục phòng hoặc mã phòng chuẩn hóa thống nhất cho việc kiểm tra trùng lịch. |

- Admin tạo lớp, xếp lịch và phân công Instructor đang hoạt động. Kiểm tra xung đột phòng, lớp, giảng viên và sinh viên đã ghi danh khi tạo, sửa hoặc khôi phục buổi học. Kiểm tra lịch của giảng viên mới khi đổi phân công. Buổi đã hủy không chiếm lịch.
- Đổi Instructor trong một transaction bằng cách đóng phân công cũ và mở phân công mới trên cùng lớp. Giảng viên mới thấy lớp và danh sách hiện tại. Giảng viên cũ mất quyền truy cập danh sách hiện tại và thao tác trên lớp. Mục “Lớp đã dạy” chỉ đọc và chỉ hiển thị dữ liệu trong phạm vi thời gian được phân công có thể xác minh.
- Dùng vòng đời `Planned → Open → InProgress → Completed` và trạng thái `Cancelled`. Giữ cơ chế khóa lớp nếu dự án đang dùng. Lớp hoặc kỳ đã khóa chặn thay đổi ghi danh và phân công. Chặn xóa môn học có lớp liên kết. Lưu trạng thái hoặc ngừng hoạt động với dữ liệu đã có lịch sử. Khi hủy lớp, kết thúc ghi danh đang hoạt động có lý do và giữ lại lịch sử học vụ.

## 4. Ghi danh, chuyển lớp và sĩ số

1. **Xếp theo Cohort.** Admin chọn học kỳ và Cohort, xem các môn dự kiến theo khung, chọn lớp học phần cho từng môn và xem trước giảng viên, số chỗ, danh sách sinh viên hoạt động cùng các lỗi. Khi xác nhận, hệ thống kiểm tra lại và ghi danh cả đợt trong một transaction. Nếu có lỗi, trả kết quả theo sinh viên và lớp để Admin điều chỉnh trước khi thử lại. Gửi lại cùng đợt không tạo bản ghi trùng.
2. **Ghi danh ngoại lệ.** Admin chọn học kỳ, môn, lớp và một hoặc nhiều sinh viên đến muộn hoặc học lại. Student có thể gửi yêu cầu học vụ theo chức năng hiện có. Chỉ thao tác của Admin được tạo hoặc thay đổi ghi danh. Yêu cầu đang chờ duyệt không chiếm chỗ.
3. **Chuyển lớp.** Admin chuyển giữa hai lớp cùng môn và cùng kỳ. Kiểm tra điều kiện lớp đích, sĩ số và lịch, bỏ qua lớp nguồn khi xét lịch của sinh viên. Trong một transaction, đổi ghi danh cũ sang `Transferred`, lưu thời điểm và lý do, tạo ghi danh mới với `FromEnrollmentId` và cùng lần học. Nếu lớp đích không hợp lệ, ghi danh cũ vẫn hoạt động.
4. **Hủy, hoàn thành và học lại.** Hủy ghi danh chuyển sang `Dropped`. Khi lớp hoàn thành, kết thúc các ghi danh còn hoạt động bằng `Completed` và giữ quyền xem lịch sử phù hợp. Học lại tạo lần học mới. Điểm, điểm danh và lịch sử gắn với lớp hoặc lần học gốc tiếp tục truy xuất được sau khi chuyển lớp.

- Chỉ ghi danh mới vào lớp `Planned` hoặc `Open`. Ngoại lệ đến muộn và chuyển lớp có thể vào lớp `InProgress` nếu Admin nhập lý do và lớp cho phép ghi. Mọi luồng đều chặn lớp `Completed`, `Cancelled`, lớp bị khóa và kỳ đã đóng. Kiểm tra hồ sơ sinh viên hoạt động và xung đột giữa các lớp trong chính đợt đang xếp.
- Cơ sở dữ liệu phải bảo đảm mỗi Student có tối đa một ghi danh `Active` cho mỗi cặp `CourseId, TermId`. Nếu dùng khóa ngoại tổng hợp và chỉ mục duy nhất có điều kiện, lấy `CourseId` và `TermId` từ lớp ở backend và buộc cặp này khớp với lớp bằng khóa ngoại. Quy tắc này cũng ngăn trùng ghi danh đang hoạt động trong cùng lớp và cho phép lưu nhiều lần học trong lịch sử.
- Với SQLite, tuần tự hóa ghi giữa các request trước khi đọc sĩ số và lịch cần kiểm tra. Dùng transaction lấy quyền ghi trước bước kiểm tra hoặc cơ chế cập nhật nguyên tử tương đương. Giữ mọi kiểm tra, cập nhật và audit trong cùng transaction. Xử lý tranh chấp hoặc lỗi ghi bằng phản hồi có thể hiểu được. Sĩ số hiện tại bằng số ghi danh `Active` của lớp và phải chính xác sau ghi danh, chuyển, hủy và hoàn thành.

## 5. Giao diện, API và nhật ký

- **Admin** quản lý tài khoản, hồ sơ, chương trình, khung môn, Intake, Cohort, học kỳ, lớp, lịch, phân công và ghi danh. Hiển thị kết quả kiểm tra trước khi xác nhận xếp lớp.
- **Instructor** xem các lớp đang phụ trách, môn đang dạy, thời khóa biểu và danh sách sinh viên trong lớp, gồm mã, tên và email. Quyền điểm danh và nhập điểm phụ thuộc lớp được phân công và quy trình hiện có.
- **Student** xem hồ sơ, môn học, lớp, trạng thái ghi danh, giảng viên và email, lịch, phòng, điểm danh và điểm đã công bố của mình. Nếu chưa có lớp, hiển thị “Chưa được xếp lớp”. Các danh sách đang học và lịch sử dùng trạng thái ghi danh tương ứng.
- Duy trì `POST /api/auth/login` và `GET /api/auth/me`. Bổ sung `POST /api/auth/activate`, `POST /api/auth/refresh` và thao tác đăng xuất thu hồi phiên. Dùng `/api/students/me` và `/api/instructors/me` hoặc route tương đương cho hồ sơ và các mục `courses`, `classes`, `timetable`. Student có thêm mục `enrollments` của mình. `GET /api/instructors/me/classes/{classId}/students` kiểm tra phân công trước khi truy vấn danh sách lớp. Trả `401` khi chưa xác thực, `403` khi thiếu quyền và `409` cho xung đột nghiệp vụ như trùng ghi danh hoặc hết chỗ.
- Dùng cùng service và dữ liệu cho MVC và API. Sau khi Admin lưu, tải lại dữ liệu liên quan. Khi người dùng mở hoặc tải lại trang, truy vấn theo quyền hiện tại để thấy thay đổi đã lưu. Ghi nhật ký cùng transaction cho cấp tài khoản, phân công, ghi danh, chuyển lớp, hủy và khóa, gồm người thực hiện, đối tượng, thời điểm, thay đổi và lý do.
- Giữ luồng điểm danh theo buổi, nhập điểm, công bố điểm và yêu cầu học vụ hiện có. Để Assignment, Submission và thang Pass/Merit/Distinction cho giai đoạn sau.

## 6. Thứ tự triển khai và nghiệm thu

Triển khai theo thứ tự nâng cấp dữ liệu và tài khoản, khung chương trình và phân công, ghi danh và chuyển lớp, rồi hoàn thiện giao diện và hồi quy. Mỗi pha cập nhật các luồng đọc và ghi liên quan trước khi chuyển sang pha kế tiếp.

1. Trên DB mới và bản sao DB cũ, chạy nâng cấp hai lần. Kiểm tra số lượng, ID, quan hệ, điểm danh và điểm đã công bố. Xác minh dữ liệu mơ hồ được báo rõ và không bị tự gán.
2. Admin cấp tài khoản Student A và Instructor B/C. Kích hoạt qua lời mời, kiểm tra link hết hạn và dùng lại, đăng nhập đúng dashboard, tải lại trang và kiểm tra quyền sau khi tài khoản bị khóa. Xác minh các trang và API đăng ký công khai vẫn bị chặn.
3. Tạo Networking `NET101`, hai lớp `NET101-01` và `NET101-02` trong cùng kỳ, phân công B và C. Xếp Cohort của A vào lớp 01. Kiểm tra Admin thấy sĩ số mới, A thấy môn, lớp và giảng viên B, còn B thấy A trong danh sách. Kiểm tra kỳ đặc biệt có thể tồn tại với danh sách lớp trống.
4. Chuyển A sang lớp 02. Kiểm tra lịch sử lớp 01, sĩ số hai lớp và quyền hiển thị của A, B và C. Thử chuyển khi lớp đích đầy để xác minh rollback. Thử đổi giảng viên, kiểm tra quyền của người cũ và danh sách của người mới.
5. Gửi hai yêu cầu đồng thời vào lớp còn một chỗ và xác nhận đúng một yêu cầu thành công. Thử ghi danh trùng môn cùng kỳ, xếp Cohort có một sinh viên xung đột, lịch trùng phòng hoặc trùng giờ, lớp đã kết thúc và kỳ đã đóng. Kiểm tra dữ liệu và audit sau mỗi lỗi.
6. Xác minh Student chỉ đọc dữ liệu của mình, Instructor chỉ truy cập lớp trong phạm vi được phân công, các API Admin chặn hai role còn lại và các chức năng điểm danh, công bố điểm, yêu cầu học vụ vẫn hoạt động trên dữ liệu đã chuyển.

Kết thúc bằng build, kiểm thử tích hợp và cập nhật README về cấu hình lời mời, các route và cách nâng cấp dữ liệu. Báo cáo các ca đã chạy, kết quả, vấn đề còn tồn tại và cách tái hiện.
