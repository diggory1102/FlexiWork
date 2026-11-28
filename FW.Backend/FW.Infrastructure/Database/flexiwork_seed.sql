-- =============================================================================
-- KỊCH BẢN SEED DATA DỮ LIỆU MẪU CHO FLEXIWORK (MySQL 8.0)
-- NGÀY TẠO: 2026-10-25
-- =============================================================================

USE flexiwork_db;

SET FOREIGN_KEY_CHECKS = 0;

-- 1. SEED PHÒNG BAN (Departments)
INSERT INTO departments (id, code, name, description) VALUES
(1, 'DEP-BOD', 'Ban Giám Đốc', 'Quản trị cấp cao và điều hành doanh nghiệp'),
(2, 'DEP-HR', 'Phòng Hành chính - Nhân sự', 'Tuyển dụng, đào tạo, quản lý chấm công & tính lương'),
(3, 'DEP-OPS', 'Khối Vận hành Chi nhánh', 'Quản lý các cơ sở, điểm bán hàng và đội ngũ nhân viên trực ca'),
(4, 'DEP-TECH', 'Phòng Kỹ thuật & Công nghệ', 'Phát triển và bảo trì hệ thống phần mềm')
ON DUPLICATE KEY UPDATE name=VALUES(name);

-- 2. SEED CHỨC VỤ (Positions)
INSERT INTO positions (id, title, base_salary_per_hour, description) VALUES
(1, 'Tổng Giám Đốc', 250000.00, 'Lãnh đạo toàn diện'),
(2, 'Trưởng phòng Nhân sự', 120000.00, 'Quản lý chính sách nhân sự & bảng công'),
(3, 'Quản lý Cửa hàng (Store Manager)', 80000.00, 'Phân ca, duyệt đơn và giám sát chi nhánh'),
(4, 'Nhân viên Bán hàng / Thu ngân', 35000.00, 'Làm việc theo ca trực tiếp tại quầy'),
(5, 'Nhân viên Pha chế / Kỹ thuật', 40000.00, 'Thực hiện nghiệp vụ ca chuyên môn')
ON DUPLICATE KEY UPDATE title=VALUES(title);

-- 3. SEED CHI NHÁNH (Branches)
-- Chi nhánh mẫu: FlexiWork Cầu Giấy (Tọa độ thực tế khu vực Duy Tân / Cầu Giấy, Hà Nội)
INSERT INTO branches (id, branch_code, name, address, phone, email, latitude, longitude, radius, status) VALUES
(1, 'CN-HN-01', 'FlexiWork Cầu Giấy', 'Tòa nhà FPT Cầu Giấy, Phố Duy Tân, Dịch Vọng Hậu, Cầu Giấy, Hà Nội', '02437689999', 'caugiay@flexiwork.vn', 21.03158400, 105.78311500, 50, 'active'),
(2, 'CN-HN-02', 'FlexiWork Hoàn Kiếm', 'Số 25 Lý Thường Kiệt, Phan Chu Trinh, Hoàn Kiếm, Hà Nội', '02439878888', 'hoankiem@flexiwork.vn', 21.02341200, 105.85214000, 60, 'active')
ON DUPLICATE KEY UPDATE name=VALUES(name);

-- 4. SEED ACCESS POINT WI-FI (Branch Wifis)
INSERT INTO branch_wifis (id, branch_id, ssid, bssid, is_active) VALUES
(1, 1, 'FlexiWork_CauGiay_Office', '00:1A:2B:3C:4D:5E', 1),
(2, 1, 'FlexiWork_CauGiay_Guest', '00:1A:2B:3C:4D:5F', 1),
(3, 2, 'FlexiWork_HoanKiem_Staff', 'AA:BB:CC:DD:EE:01', 1)
ON DUPLICATE KEY UPDATE ssid=VALUES(ssid);

-- 5. SEED VAI TRÒ (Roles)
INSERT INTO roles (id, role_name, description) VALUES
(1, 'ROLE_ADMIN', 'Quản trị viên toàn hệ thống, toàn quyền cấu hình'),
(2, 'ROLE_MANAGER', 'Quản lý chi nhánh / Trưởng bộ phận, duyệt đơn và phân ca'),
(3, 'ROLE_EMPLOYEE', 'Nhân viên ca kíp, thực hiện chấm công và báo cáo công việc'),
(4, 'ROLE_HR', 'Bộ phận Nhân sự, quản lý hồ sơ, đơn từ và bảng công toàn doanh nghiệp')
ON DUPLICATE KEY UPDATE role_name=VALUES(role_name);

-- 6. SEED TÀI KHOẢN NGƯỜI DÙNG (Users)
-- Mật khẩu của TẤT CẢ tài khoản mẫu: Admin@123 (hash BCrypt, work factor 11)
INSERT INTO users (id, employee_code, email, password_hash, full_name, phone_number, branch_id, department_id, position_id, employment_type, hire_date, status) VALUES
(1, 'EMP001', 'admin@flexiwork.vn', '$2a$11$4Qh91q1jTQsWXpeAgFjJdOEzx.XmGK.eTcYcFdxy5yC/NpZH9EZKO', 'Nguyễn Quản Trị', '0901234567', 1, 1, 1, 'full_time', '2024-01-02', 'active'),
(2, 'EMP002', 'manager.cg@flexiwork.vn', '$2a$11$4Qh91q1jTQsWXpeAgFjJdOEzx.XmGK.eTcYcFdxy5yC/NpZH9EZKO', 'Trần Quản Lý', '0912345678', 1, 3, 3, 'full_time', '2024-03-01', 'active'),
(3, 'EMP003', 'nhanvien.cg@flexiwork.vn', '$2a$11$4Qh91q1jTQsWXpeAgFjJdOEzx.XmGK.eTcYcFdxy5yC/NpZH9EZKO', 'Lê Văn Nhân Viên', '0923456789', 1, 3, 4, 'part_time', '2025-06-15', 'active'),
(4, 'EMP004', 'hr@flexiwork.vn', '$2a$11$4Qh91q1jTQsWXpeAgFjJdOEzx.XmGK.eTcYcFdxy5yC/NpZH9EZKO', 'Phạm Nhân Sự', '0934567890', NULL, 2, 2, 'full_time', '2024-02-01', 'active')
ON DUPLICATE KEY UPDATE full_name=VALUES(full_name), password_hash=VALUES(password_hash);

-- 7. GÁN VAI TRÒ CHO NGƯỜI DÙNG (User Roles)
INSERT INTO user_roles (user_id, role_id) VALUES
(1, 1), -- EMP001 -> ADMIN
(2, 2), -- EMP002 -> MANAGER
(3, 3), -- EMP003 -> EMPLOYEE
(4, 4)  -- EMP004 -> HR
ON DUPLICATE KEY UPDATE assigned_at=NOW();

-- 8. SEED HỒ SƠ FACE ID (Face Profiles)
-- Vector mẫu 128 số float giả lập cho nhân viên EMP003
INSERT INTO face_profiles (id, user_id, face_encoding, sample_image_url) VALUES
(1, 3, '[-0.1245, 0.0892, 0.2311, -0.0543, 0.1122, 0.0431, -0.1982, 0.0765, 0.1342, -0.0871, 0.0219, -0.0432]', 'https://res.cloudinary.com/flexiwork/image/upload/v1/samples/faces/emp003_sample.jpg')
ON DUPLICATE KEY UPDATE updated_at=NOW();

-- 9. SEED KHUNG CA LÀM VIỆC (Shifts)
INSERT INTO shifts (id, shift_code, name, start_time, end_time, break_minutes, work_units, is_night_shift, is_cross_day) VALUES
(1, 'CA-SANG', 'Ca sáng chuẩn', '08:00:00', '12:00:00', 0, 1.00, 0, 0),
(2, 'CA-CHIEU', 'Ca chiều chuẩn', '13:00:00', '17:00:00', 0, 1.00, 0, 0),
(3, 'CA-TOI', 'Ca tối bán thời gian', '18:00:00', '22:00:00', 0, 1.00, 0, 0),
(4, 'CA-DEM', 'Ca đêm bảo vệ & vệ sinh', '22:00:00', '06:00:00', 60, 1.50, 1, 1)
ON DUPLICATE KEY UPDATE name=VALUES(name);

-- 10. SEED DANH MỤC LOẠI ĐƠN (Leave Types)
INSERT INTO leave_types (id, name, category, is_paid, deducts_balance, requires_attachment, description) VALUES
(1, 'Nghỉ phép năm (Annual Leave)', 'leave', 1, 1, 0, 'Có hưởng lương, trừ vào quỹ phép năm'),
(2, 'Nghỉ ốm / Khám chữa bệnh', 'leave', 1, 0, 1, 'Cần ảnh giấy khám / đơn thuốc'),
(3, 'Nghỉ việc riêng không hưởng lương', 'leave', 0, 0, 0, NULL),
(4, 'Đơn xin đổi ca làm việc', 'shift_swap', 1, 0, 0, 'Đổi ca với đồng nghiệp hoặc nhờ đồng nghiệp làm thay — đồng nghiệp phải đồng ý trước'),
(5, 'Đơn xin làm thêm giờ (OT)', 'overtime', 1, 0, 0, NULL),
(6, 'Giải trình đi muộn / về sớm', 'explanation', 1, 0, 0, 'Giải trình cho một lượt chấm công đi muộn, về sớm hoặc đang chờ duyệt')
ON DUPLICATE KEY UPDATE name = VALUES(name), category = VALUES(category), deducts_balance = VALUES(deducts_balance);

-- 11. SEED QUỸ PHÉP NĂM (Leave Balances)
INSERT INTO leave_balances (id, user_id, year, total_days, used_days, remaining_days) VALUES
(1, 3, 2026, 12.0, 1.0, 11.0)
ON DUPLICATE KEY UPDATE remaining_days=VALUES(remaining_days);

-- 12. SEED ĐẦU VIỆC CHUẨN THEO CA (Shift Tasks)
INSERT INTO shift_tasks (id, shift_id, title, description, phase, sort_order, is_mandatory, requires_photo) VALUES
(1, 1, 'Kiểm tra vệ sinh và mở cửa cửa hàng', 'Bật đèn, điều hòa, kiểm tra khu vực bàn đón khách', 'start', 1, 1, 1),
(2, 1, 'Kiểm đếm tiền đầu ca tại két', 'Đếm tiền mặt và ghi vào biên bản bàn giao đầu ca', 'start', 2, 1, 0),
(3, 2, 'Bàn giao quỹ tiền mặt cuối ngày', 'Chốt số liệu doanh thu POS và niêm phong túi tiền', 'end', 1, 1, 1),
(4, 4, 'Khóa cổng và kiểm tra hệ thống PCCC', 'Đảm bảo cửa cuốn hạ hết và ngắt nguồn điện không thiết yếu', 'end', 1, 1, 1)
ON DUPLICATE KEY UPDATE title = VALUES(title), phase = VALUES(phase), requires_photo = VALUES(requires_photo);

-- 13. -- Quy tắc vi phạm & số công chuẩn mặc định (HR sửa được trên Web Admin)
INSERT INTO violation_rules (violation_type, min_minutes, deduct_work_units, penalty_amount, description) VALUES
('late', 1, 0.00, 20000, 'Đi muộn quá số phút cho phép của ca'),
('late', 15, 0.00, 50000, 'Đi muộn từ 15 phút'),
('late', 60, 0.50, 50000, 'Đi muộn từ 60 phút: trừ nửa công'),
('early_leave', 1, 0.00, 20000, 'Về sớm quá số phút cho phép của ca'),
('early_leave', 15, 0.00, 50000, 'Về sớm từ 15 phút'),
('early_leave', 60, 0.50, 50000, 'Về sớm từ 60 phút: trừ nửa công')
ON DUPLICATE KEY UPDATE description = description;

INSERT INTO system_settings (setting_key, setting_value, description) VALUES
('availability_deadline_day', '4', 'Hạn đăng ký lịch rảnh cho tuần sau: thứ trong tuần (1 = Thứ Hai … 7 = Chủ nhật)'),
('availability_deadline_time', '12:00', 'Hạn đăng ký lịch rảnh cho tuần sau: giờ HH:mm'),
('schedule_max_shifts_per_day', '1', 'Tự phân ca: số ca tối đa mỗi người mỗi ngày'),
('schedule_part_time_max_weekly_hours', '40', 'Tự phân ca: số giờ tối đa mỗi tuần của nhân viên bán thời gian'),
('schedule_min_rest_hours', '8', 'Tự phân ca: số giờ nghỉ tối thiểu giữa hai ca'),
('standard_work_days', '26', 'Số công chuẩn trong tháng (dùng tính lương nhân viên toàn thời gian)'),
('annual_leave_days', '12', 'Số ngày phép năm mặc định của mỗi nhân viên (khi chưa khởi tạo quỹ phép riêng)'),
('overtime_multiplier', '1.5', 'Hệ số tiền làm thêm giờ (OT) so với đơn giá giờ')
ON DUPLICATE KEY UPDATE setting_key = setting_key;

-- 14. Phụ cấp mặc định (HR sửa được trên Web Admin)
INSERT INTO allowances (id, name, basis, amount, apply_to_all, description) VALUES
(1, 'Phụ cấp ca đêm', 'night_shift', 30000, 1, 'Mỗi ca đêm đã làm'),
(2, 'Phụ cấp ca gãy', 'split_day', 20000, 1, 'Mỗi ngày làm ca gãy'),
(3, 'Phụ cấp ăn trưa', 'monthly', 500000, 0, 'Cố định theo tháng, gán riêng cho từng nhân viên')
ON DUPLICATE KEY UPDATE name = VALUES(name);

-- Lương cơ bản mẫu cho nhân viên toàn thời gian (theo chức vụ)
UPDATE users SET base_salary = CASE position_id WHEN 1 THEN 40000000 WHEN 2 THEN 20000000 WHEN 3 THEN 15000000 ELSE 9000000 END
WHERE employment_type = 'full_time' AND base_salary IS NULL;

SET FOREIGN_KEY_CHECKS = 1;
