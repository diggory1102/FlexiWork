-- =============================================================================
-- HỆ THỐNG QUẢN LÝ CHẤM CÔNG & NHÂN SỰ FLEXIWORK
-- CƠ SỞ DỮ LIỆU: MySQL 8.0 (InnoDB, utf8mb4_unicode_ci)
-- MÔ THỨC CHUẨN HÓA: 3NF (Third Normal Form)
-- TỐI ƯU HÓA: .NET Clean Architecture + Micro-ORM Dapper
-- NGÀY TẠO: 2026-10-25
-- =============================================================================

CREATE DATABASE IF NOT EXISTS flexiwork_db 
CHARACTER SET utf8mb4 
COLLATE utf8mb4_unicode_ci;

USE flexiwork_db;

-- Tắt kiểm tra khóa ngoại tạm thời để khởi tạo/reset an toàn
SET FOREIGN_KEY_CHECKS = 0;

DROP TABLE IF EXISTS attrition_risk_snapshots;
DROP TABLE IF EXISTS assistant_drafts;
DROP TABLE IF EXISTS assistant_messages;
DROP TABLE IF EXISTS assistant_conversations;
DROP TABLE IF EXISTS user_secondary_positions;
DROP TABLE IF EXISTS shift_position_requirements;
DROP TABLE IF EXISTS availability_slots;
DROP TABLE IF EXISTS availability_weeks;
DROP TABLE IF EXISTS shift_staffing_rules;
DROP TABLE IF EXISTS payslip_items;
DROP TABLE IF EXISTS payslips;
DROP TABLE IF EXISTS payroll_periods;
DROP TABLE IF EXISTS user_allowances;
DROP TABLE IF EXISTS allowances;
DROP TABLE IF EXISTS monthly_timesheets;
DROP TABLE IF EXISTS user_push_tokens;
DROP TABLE IF EXISTS notifications;
DROP TABLE IF EXISTS messages;
DROP TABLE IF EXISTS conversation_members;
DROP TABLE IF EXISTS conversations;
DROP TABLE IF EXISTS shift_task_assignments;
DROP TABLE IF EXISTS shift_tasks;
DROP TABLE IF EXISTS leave_balance_adjustments;
DROP TABLE IF EXISTS leave_balances;
DROP TABLE IF EXISTS leave_requests;
DROP TABLE IF EXISTS leave_types;
DROP TABLE IF EXISTS attendance_attempts;
DROP TABLE IF EXISTS attendance_logs;
DROP TABLE IF EXISTS schedules;
DROP TABLE IF EXISTS violation_rules;
DROP TABLE IF EXISTS system_settings;
DROP TABLE IF EXISTS shifts;
DROP TABLE IF EXISTS face_profiles;
DROP TABLE IF EXISTS user_roles;
DROP TABLE IF EXISTS roles;
DROP TABLE IF EXISTS users;
DROP TABLE IF EXISTS positions;
DROP TABLE IF EXISTS departments;
DROP TABLE IF EXISTS branch_wifis;
DROP TABLE IF EXISTS branches;

SET FOREIGN_KEY_CHECKS = 1;

-- =============================================================================
-- 1. NHÓM BẢNG CẤU HÌNH TỔ CHỨC & CHI NHÁNH
-- =============================================================================

-- 1.1. Chi nhánh & Tọa độ Geofence (Branches)
CREATE TABLE branches (
    id INT AUTO_INCREMENT PRIMARY KEY,
    branch_code VARCHAR(20) NOT NULL UNIQUE,
    name VARCHAR(150) NOT NULL,
    address VARCHAR(255) NOT NULL,
    phone VARCHAR(15) NULL,
    email VARCHAR(100) NULL,
    latitude DECIMAL(10, 8) NOT NULL COMMENT 'Vĩ độ tâm chi nhánh',
    longitude DECIMAL(11, 8) NOT NULL COMMENT 'Kinh độ tâm chi nhánh',
    radius INT NOT NULL DEFAULT 50 COMMENT 'Bán kính Geofence hợp lệ (mét)',
    status VARCHAR(20) NOT NULL DEFAULT 'active' COMMENT 'active, inactive',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    INDEX idx_branches_coords (latitude, longitude),
    INDEX idx_branches_status (status, is_deleted)
) ENGINE=InnoDB COMMENT='Thông tin chi nhánh & tọa độ Geofence';

-- 1.2. Danh sách Access Point Wi-Fi nội bộ (Branch Wifis)
CREATE TABLE branch_wifis (
    id INT AUTO_INCREMENT PRIMARY KEY,
    branch_id INT NOT NULL,
    ssid VARCHAR(100) NOT NULL COMMENT 'Tên mạng hiển thị',
    bssid VARCHAR(17) NOT NULL COMMENT 'Địa chỉ MAC Wi-Fi (XX:XX:XX:XX:XX:XX)',
    is_active TINYINT(1) NOT NULL DEFAULT 1,
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE CASCADE,
    INDEX idx_branch_wifis_lookup (bssid, is_active)
) ENGINE=InnoDB COMMENT='BSSID Wi-Fi hợp lệ cho chấm công từng chi nhánh';

-- 1.3. Phòng ban (Departments)
CREATE TABLE departments (
    id INT AUTO_INCREMENT PRIMARY KEY,
    code VARCHAR(20) NOT NULL UNIQUE,
    name VARCHAR(100) NOT NULL,
    description VARCHAR(255) NULL,
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB COMMENT='Phòng ban công ty';

-- 1.4. Chức vụ & Đơn giá lương giờ (Positions)
CREATE TABLE positions (
    id INT AUTO_INCREMENT PRIMARY KEY,
    title VARCHAR(100) NOT NULL,
    base_salary_per_hour DECIMAL(12, 2) NOT NULL DEFAULT 0.00,
    description VARCHAR(255) NULL,
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB COMMENT='Chức danh và mức lương cơ sở theo giờ';

-- =============================================================================
-- 2. NHÓM BẢNG NGƯỜI DÙNG, PHÂN QUYỀN & SINH TRẮC HỌC (FACE ID)
-- =============================================================================

-- 2.1. Tài khoản & Hồ sơ nhân sự (Users)
CREATE TABLE users (
    id INT AUTO_INCREMENT PRIMARY KEY,
    employee_code VARCHAR(20) NOT NULL UNIQUE,
    email VARCHAR(120) NOT NULL UNIQUE,
    password_hash VARCHAR(255) NOT NULL,
    full_name VARCHAR(100) NOT NULL,
    phone_number VARCHAR(15) NULL,
    avatar_url VARCHAR(255) NULL,
    branch_id INT NULL,
    department_id INT NULL,
    position_id INT NULL,
    employment_type VARCHAR(20) NOT NULL DEFAULT 'full_time' COMMENT 'Loại hợp đồng: full_time, part_time',
    hire_date DATE NULL COMMENT 'Ngày vào làm',
    base_salary DECIMAL(14, 0) NULL COMMENT 'Lương cơ bản tháng (toàn thời gian); NULL = chưa cấu hình',
    hourly_rate DECIMAL(12, 2) NULL COMMENT 'Đơn giá giờ riêng (bán thời gian); NULL = theo chức vụ',
    status VARCHAR(20) NOT NULL DEFAULT 'active' COMMENT 'active, suspended, left',
    must_change_password TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Bắt buộc đổi mật khẩu tạm ở lần đăng nhập tới',
    password_changed_at DATETIME NULL COMMENT 'Lần đổi mật khẩu gần nhất (UTC) — JWT cấp trước thời điểm này bị thu hồi',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE SET NULL,
    FOREIGN KEY (department_id) REFERENCES departments(id) ON DELETE SET NULL,
    FOREIGN KEY (position_id) REFERENCES positions(id) ON DELETE SET NULL,
    INDEX idx_users_branch (branch_id, status),
    INDEX idx_users_dept (department_id)
) ENGINE=InnoDB COMMENT='Hồ sơ nhân viên & tài khoản hệ thống';

-- 2.2. Danh mục vai trò (Roles)
CREATE TABLE roles (
    id INT AUTO_INCREMENT PRIMARY KEY,
    role_name VARCHAR(50) NOT NULL UNIQUE COMMENT 'ROLE_ADMIN, ROLE_HR, ROLE_MANAGER, ROLE_EMPLOYEE',
    description VARCHAR(255) NULL
) ENGINE=InnoDB COMMENT='Vai trò bảo mật RBAC';

-- 2.3. Bảng phân quyền User - Role (User Roles)
CREATE TABLE user_roles (
    user_id INT NOT NULL,
    role_id INT NOT NULL,
    assigned_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (user_id, role_id),
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    FOREIGN KEY (role_id) REFERENCES roles(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Bảng liên kết quan hệ N-N Người dùng và Vai trò';

-- 2.4. Vector khuôn mặt Face ID (Face Profiles)
CREATE TABLE face_profiles (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL UNIQUE,
    face_encoding JSON NOT NULL COMMENT 'Vector đặc trưng khuôn mặt 512 chiều (InsightFace buffalo_sc)',
    sample_image_url VARCHAR(255) NOT NULL COMMENT 'Ảnh gốc dùng để trích xuất vector',
    sample_image_public_id VARCHAR(255) NULL COMMENT 'Mã ảnh trên Cloudinary — xóa ảnh cũ khi đăng ký lại',
    model_name VARCHAR(50) NOT NULL DEFAULT 'buffalo_sc' COMMENT 'Mô hình trích xuất vector (vector khác mô hình không so khớp được)',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Hồ sơ sinh trắc học Face ID phục vụ đối soát chấm công';

-- =============================================================================
-- 3. NHÓM BẢNG KHUNG CA & PHÂN LỊCH LÀM VIỆC (SHIFTS & SCHEDULES)
-- =============================================================================

-- 3.1. Danh mục khung ca (Shifts)
CREATE TABLE shifts (
    id INT AUTO_INCREMENT PRIMARY KEY,
    shift_code VARCHAR(20) NOT NULL UNIQUE,
    name VARCHAR(100) NOT NULL,
    branch_id INT NULL COMMENT 'Chi nhánh sở hữu ca; NULL = ca dùng chung mọi chi nhánh',
    start_time TIME NOT NULL,
    end_time TIME NOT NULL,
    break_minutes INT NOT NULL DEFAULT 0,
    work_units DECIMAL(3, 2) NOT NULL DEFAULT 1.00 COMMENT 'Hệ số công quy đổi (1.00, 0.50...)',
    is_night_shift TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Ca đêm, có tính phụ cấp',
    is_cross_day TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Ca kết thúc vào ngày hôm sau (end_time <= start_time)',
    late_grace_minutes INT NOT NULL DEFAULT 5 COMMENT 'Số phút check-in trễ được phép, chưa tính đi muộn',
    early_leave_grace_minutes INT NOT NULL DEFAULT 5 COMMENT 'Số phút check-out sớm được phép, chưa tính về sớm',
    min_staff INT NULL COMMENT 'Số người tối thiểu mỗi ngày (mỗi chi nhánh); NULL = không yêu cầu',
    max_staff INT NULL COMMENT 'Số người tối đa mỗi ngày (mỗi chi nhánh); NULL = không giới hạn',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE RESTRICT,
    INDEX idx_shifts_branch (branch_id)
) ENGINE=InnoDB COMMENT='Khai báo khung ca làm việc';

-- 3.2b. Ngoại lệ định biên ca theo chi nhánh: ghi đè số người tối thiểu / tối đa mặc định của ca cho một ngày hoặc một thứ trong tuần
CREATE TABLE shift_staffing_rules (
    id INT AUTO_INCREMENT PRIMARY KEY,
    branch_id INT NOT NULL,
    shift_id INT NOT NULL,
    scope_key VARCHAR(20) NOT NULL COMMENT 'date:yyyy-MM-dd (một ngày cụ thể) hoặc dow:1..7 (mọi thứ Hai … Chủ nhật hằng tuần)',
    min_staff INT NULL COMMENT 'Thay cho shifts.min_staff trong phạm vi này; NULL = không yêu cầu',
    max_staff INT NULL COMMENT 'Thay cho shifts.max_staff trong phạm vi này; NULL = không giới hạn',
    note VARCHAR(255) NULL COMMENT 'Lý do, VD Tiệc đặt bàn công ty ABC',
    created_by INT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_staffing_rule (branch_id, shift_id, scope_key),
    CONSTRAINT fk_staffing_rule_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE CASCADE,
    CONSTRAINT fk_staffing_rule_shift FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE CASCADE,
    CONSTRAINT fk_staffing_rule_user FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL
) ENGINE=InnoDB COMMENT='Ngoại lệ định biên ca theo chi nhánh (ngày cụ thể / thứ trong tuần)';

-- 3.2c. Lịch rảnh nhân viên đăng ký theo tuần (tự phân ca): tuần đã nộp và các ô (ngày, ca) làm được
CREATE TABLE availability_weeks (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    week_start DATE NOT NULL COMMENT 'Thứ Hai của tuần đăng ký',
    submitted_at DATETIME NOT NULL COMMENT 'Lần nộp / sửa gần nhất',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_availability_week (user_id, week_start),
    INDEX idx_availability_week_start (week_start),
    CONSTRAINT fk_availability_week_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Lịch rảnh nhân viên đã nộp theo tuần';

CREATE TABLE availability_slots (
    week_id BIGINT NOT NULL,
    work_date DATE NOT NULL,
    shift_id INT NOT NULL,
    PRIMARY KEY (week_id, work_date, shift_id),
    CONSTRAINT fk_availability_slot_week FOREIGN KEY (week_id) REFERENCES availability_weeks(id) ON DELETE CASCADE,
    CONSTRAINT fk_availability_slot_shift FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Các ca nhân viên làm được trong tuần đã nộp lịch rảnh';

-- 3.2d. Định biên theo vị trí của ca tại chi nhánh (mặc định hoặc ngoại lệ theo thứ / ngày)
CREATE TABLE shift_position_requirements (
    id INT AUTO_INCREMENT PRIMARY KEY,
    branch_id INT NOT NULL,
    shift_id INT NOT NULL,
    scope_key VARCHAR(20) NOT NULL COMMENT 'default (mọi ngày), dow:1..7 (theo thứ) hoặc date:yyyy-MM-dd (một ngày)',
    position_id INT NOT NULL,
    headcount INT NOT NULL COMMENT 'Số người cần cho chức vụ này; 0 = phạm vi này không cần',
    created_by INT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_position_requirement (branch_id, shift_id, scope_key, position_id),
    CONSTRAINT fk_position_req_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE CASCADE,
    CONSTRAINT fk_position_req_shift FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE CASCADE,
    CONSTRAINT fk_position_req_position FOREIGN KEY (position_id) REFERENCES positions(id) ON DELETE CASCADE,
    CONSTRAINT fk_position_req_user FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL
) ENGINE=InnoDB COMMENT='Định biên theo vị trí của ca tại chi nhánh';

-- 3.2e. Chức vụ kiêm nhiệm: những vị trí nhân viên làm thay được ngoài chức vụ chính
CREATE TABLE user_secondary_positions (
    user_id INT NOT NULL,
    position_id INT NOT NULL,
    created_by INT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (user_id, position_id),
    CONSTRAINT fk_secondary_position_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_secondary_position_position FOREIGN KEY (position_id) REFERENCES positions(id) ON DELETE CASCADE,
    CONSTRAINT fk_secondary_position_creator FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL
) ENGINE=InnoDB COMMENT='Chức vụ kiêm nhiệm của nhân viên';

-- 3.3. Quy tắc xử lý vi phạm giờ giấc (Violation Rules) — theo bậc, áp dụng toàn công ty
CREATE TABLE violation_rules (
    id INT AUTO_INCREMENT PRIMARY KEY,
    violation_type VARCHAR(20) NOT NULL COMMENT 'late, early_leave',
    min_minutes INT NOT NULL COMMENT 'Áp dụng khi số phút vi phạm từ mức này trở lên (chọn bậc cao nhất thỏa mãn)',
    deduct_work_units DECIMAL(4, 2) NOT NULL DEFAULT 0.00 COMMENT 'Số công bị trừ',
    penalty_amount DECIMAL(12, 0) NOT NULL DEFAULT 0 COMMENT 'Tiền phạt (VNĐ)',
    description VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_violation_tier (violation_type, min_minutes)
) ENGINE=InnoDB COMMENT='Bậc trừ công / phạt tiền khi đi muộn, về sớm';

-- 3.4. Tham số hệ thống dạng khóa - giá trị (System Settings)
CREATE TABLE system_settings (
    setting_key VARCHAR(50) PRIMARY KEY,
    setting_value VARCHAR(255) NOT NULL,
    description VARCHAR(255) NULL,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB COMMENT='Tham số cấu hình toàn hệ thống (VD: standard_work_days = số công chuẩn tháng)';

-- 3.2. Lịch phân ca chi tiết (Schedules)
CREATE TABLE schedules (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    shift_id INT NOT NULL,
    branch_id INT NOT NULL,
    position_id INT NULL COMMENT 'Vị trí đứng trong ca; NULL = theo chức vụ chính',
    work_date DATE NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'scheduled' COMMENT 'scheduled, in_progress, completed, absent, cancelled, on_leave',
    is_published TINYINT(1) NOT NULL DEFAULT 0 COMMENT '0: Lịch nháp (nhân viên chưa thấy), 1: Đã công bố',
    published_at DATETIME NULL,
    created_by INT NULL COMMENT 'Người xếp lịch (Quản lý / HR)',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE RESTRICT,
    FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE RESTRICT,
    FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL,
    UNIQUE KEY uq_user_shift_date (user_id, shift_id, work_date),
    INDEX idx_schedule_lookup (work_date, branch_id),
    INDEX idx_schedule_user_date (user_id, work_date)
) ENGINE=InnoDB COMMENT='Lịch phân ca thực tế theo ngày của nhân viên';

-- =============================================================================
-- 4. NHÓM BẢNG CHẤM CÔNG ĐA LỚP (ATTENDANCE LOGS)
-- =============================================================================

-- 4.1. Nhật ký điểm danh đa lớp (Check-in & Check-out toàn diện)
CREATE TABLE attendance_logs (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    schedule_id BIGINT NULL COMMENT 'Ca được chấm công (mỗi ca tối đa 1 bản ghi); NULL nếu lịch đã bị xóa',
    user_id INT NOT NULL,
    branch_id INT NOT NULL COMMENT 'Chi nhánh nơi làm ca',
    work_date DATE NOT NULL COMMENT 'Ngày công = ngày bắt đầu ca (ca qua đêm tính vào ngày bắt đầu)',

    -- Check-in: minh chứng 3 lớp
    checkin_time DATETIME NOT NULL,
    checkin_image_url VARCHAR(255) NOT NULL COMMENT 'Ảnh selfie lúc vào (Cloudinary)',
    checkin_lat DECIMAL(12, 8) NOT NULL,
    checkin_lng DECIMAL(12, 8) NOT NULL,
    checkin_accuracy DOUBLE NULL COMMENT 'Sai số GPS điện thoại báo cáo (m)',
    checkin_distance DOUBLE NOT NULL COMMENT 'Khoảng cách Haversine tới tâm chi nhánh (m)',
    checkin_bssid VARCHAR(17) NULL COMMENT 'BSSID Wi-Fi điện thoại bắt được lúc vào',
    checkin_wifi_matched TINYINT(1) NOT NULL DEFAULT 0 COMMENT 'BSSID khớp Wi-Fi nội bộ của chi nhánh',
    checkin_face_matched TINYINT(1) NOT NULL DEFAULT 0,
    checkin_face_score DOUBLE NULL COMMENT 'Độ tương đồng cosine với khuôn mặt mẫu (0–1)',
    checkin_device_id VARCHAR(100) NULL COMMENT 'Mã thiết bị — phát hiện 1 điện thoại chấm công cho nhiều người',

    -- Check-out
    checkout_time DATETIME NULL,
    checkout_image_url VARCHAR(255) NULL,
    checkout_lat DECIMAL(12, 8) NULL,
    checkout_lng DECIMAL(12, 8) NULL,
    checkout_accuracy DOUBLE NULL,
    checkout_distance DOUBLE NULL,
    checkout_bssid VARCHAR(17) NULL,
    checkout_wifi_matched TINYINT(1) NOT NULL DEFAULT 0,
    checkout_face_matched TINYINT(1) NOT NULL DEFAULT 0,
    checkout_face_score DOUBLE NULL,
    checkout_device_id VARCHAR(100) NULL,

    -- Đối soát
    late_minutes INT NOT NULL DEFAULT 0 COMMENT 'Số phút đi muộn so với giờ bắt đầu ca',
    early_minutes INT NOT NULL DEFAULT 0 COMMENT 'Số phút về sớm so với giờ kết thúc ca',
    actual_work_hours DECIMAL(4, 2) NOT NULL DEFAULT 0.00 COMMENT 'Giờ làm thực tế (đã trừ giờ nghỉ)',
    status VARCHAR(20) NOT NULL DEFAULT 'valid' COMMENT 'valid, pending_approval, invalid',
    note VARCHAR(255) NULL COMMENT 'Lý do hệ thống ghi lại (VD: Wi-Fi không khớp → chờ duyệt)',
    reviewed_by INT NULL COMMENT 'Quản lý / HR duyệt bản ghi chờ duyệt',
    reviewed_at DATETIME NULL,
    review_note VARCHAR(255) NULL,
    checkout_adjusted_by INT NULL COMMENT 'Quản lý / HR điều chỉnh giờ ra thủ công (nhân viên quên check-out)',
    checkout_adjusted_at DATETIME NULL,
    checkout_adjust_note VARCHAR(255) NULL COMMENT 'Lý do điều chỉnh giờ ra',

    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    CONSTRAINT fk_attendance_schedule FOREIGN KEY (schedule_id) REFERENCES schedules(id) ON DELETE SET NULL,
    CONSTRAINT fk_attendance_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_attendance_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE RESTRICT,
    CONSTRAINT fk_attendance_reviewer FOREIGN KEY (reviewed_by) REFERENCES users(id) ON DELETE SET NULL,
    CONSTRAINT fk_attendance_adjuster FOREIGN KEY (checkout_adjusted_by) REFERENCES users(id) ON DELETE SET NULL,
    UNIQUE KEY uq_attendance_schedule (schedule_id),
    INDEX idx_attendance_user_date (user_id, work_date),
    INDEX idx_attendance_branch_date (branch_id, work_date),
    INDEX idx_attendance_status (status),
    INDEX idx_attendance_device_date (checkin_device_id, work_date)
) ENGINE=InnoDB COMMENT='Nhật ký đối soát chấm công đa lớp: GPS + Wi-Fi + Face ID';

-- 4.2. Nhật ký mọi lượt bấm chấm công, kể cả bị từ chối (Task 6.5 — thống kê thí nghiệm; không có khóa ngoại)
CREATE TABLE attendance_attempts (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    branch_id INT NULL COMMENT 'Chi nhánh của ca (NULL nếu bị chặn trước khi xác định được ca)',
    schedule_id BIGINT NULL,
    action VARCHAR(10) NOT NULL COMMENT 'check_in | check_out',
    attempted_at DATETIME NOT NULL,
    outcome VARCHAR(20) NOT NULL COMMENT 'accepted | pending_approval | rejected | error',
    stage VARCHAR(20) NOT NULL COMMENT 'Lớp xử lý khi kết thúc: validate | time | gps | face | wifi | save',
    message VARCHAR(255) NULL COMMENT 'Lý do từ chối / thông báo trả về',
    latitude DECIMAL(12, 8) NULL,
    longitude DECIMAL(12, 8) NULL,
    accuracy DOUBLE NULL COMMENT 'Sai số GPS điện thoại báo cáo (m)',
    distance DOUBLE NULL COMMENT 'Khoảng cách tới tâm chi nhánh (m)',
    is_mocked TINYINT(1) NOT NULL DEFAULT 0 COMMENT 'Hệ điều hành báo vị trí giả lập',
    bssid VARCHAR(17) NULL,
    wifi_status VARCHAR(20) NULL COMMENT 'matched | not_matched | no_wifi_info | not_required',
    face_score DOUBLE NULL COMMENT 'Độ tương đồng cosine (NULL nếu chưa tới lớp khuôn mặt)',
    face_threshold DOUBLE NULL,
    duration_ms INT NOT NULL DEFAULT 0 COMMENT 'Thời gian máy chủ xử lý toàn bộ lượt (ms)',
    device_id VARCHAR(100) NULL,
    INDEX idx_attempt_user_time (user_id, attempted_at),
    INDEX idx_attempt_time (attempted_at)
) ENGINE=InnoDB COMMENT='Nhật ký mọi lượt chấm công, kể cả bị từ chối (thí nghiệm Task 6.5)';

-- =============================================================================
-- 5. NHÓM BẢNG QUẢN LÝ ĐƠN TỪ & NGHỈ PHÉP (LEAVE & REQUESTS)
-- =============================================================================

-- 5.1. Phân loại đơn từ (Leave Types) — HR/Admin cấu hình (UC 1.4)
CREATE TABLE leave_types (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(100) NOT NULL COMMENT 'Nghỉ phép năm, Nghỉ không lương, Đổi ca, Làm thêm giờ OT, Giải trình đi muộn/về sớm',
    category VARCHAR(20) NOT NULL DEFAULT 'leave' COMMENT 'leave: nghỉ theo ngày, shift_swap: đổi ca / nhờ làm thay, overtime: làm thêm giờ, explanation: giải trình đi muộn/về sớm',
    description VARCHAR(255) NULL,
    is_paid TINYINT(1) NOT NULL DEFAULT 1 COMMENT '1: Có hưởng lương',
    deducts_balance TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Trừ quỹ phép năm khi được duyệt (chỉ áp dụng loại nghỉ)',
    requires_attachment TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Bắt buộc gửi kèm minh chứng',
    is_active TINYINT(1) NOT NULL DEFAULT 1 COMMENT '0: Ngừng nhận đơn mới loại này',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    INDEX idx_leave_type_category (category)
) ENGINE=InnoDB COMMENT='Danh mục các loại đơn từ';

-- 5.2. Đơn từ / Yêu cầu phê duyệt (Leave Requests) — nghỉ, đổi ca, OT, giải trình
CREATE TABLE leave_requests (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL COMMENT 'Người tạo đơn',
    branch_id INT NULL COMMENT 'Chi nhánh xử lý đơn (chi nhánh của người tạo / của ca đổi) — phạm vi duyệt của Quản lý',
    leave_type_id INT NOT NULL,
    start_date DATE NOT NULL COMMENT 'Ngày bắt đầu nghỉ / ngày của ca đổi / ngày OT / ngày công được giải trình',
    end_date DATE NOT NULL,
    duration_days DECIMAL(3, 1) NOT NULL DEFAULT 0.0 COMMENT 'Số ngày nghỉ (chỉ đơn nghỉ)',

    -- Dành riêng cho đơn làm thêm giờ (OT)
    start_at DATETIME NULL COMMENT 'Giờ bắt đầu OT',
    end_at DATETIME NULL COMMENT 'Giờ kết thúc OT (có thể sang ngày hôm sau)',
    duration_hours DECIMAL(5, 2) NULL COMMENT 'Số giờ OT',

    -- Dành riêng cho đơn đổi ca
    target_user_id INT NULL COMMENT 'Người được yêu cầu đổi ca / làm thay',
    source_schedule_id BIGINT NULL COMMENT 'Ca muốn đổi của người tạo đơn',
    target_schedule_id BIGINT NULL COMMENT 'Ca muốn nhận của người được đổi (NULL = nhờ làm thay, không nhận ca lại)',
    peer_responded_at DATETIME NULL COMMENT 'Thời điểm đồng nghiệp đồng ý / từ chối đổi ca',
    peer_note VARCHAR(255) NULL,

    -- Dành riêng cho đơn giải trình
    attendance_log_id BIGINT NULL COMMENT 'Lượt chấm công được giải trình (đi muộn / về sớm / chờ duyệt)',

    reason TEXT NOT NULL,
    attachment_url VARCHAR(255) NULL,
    attachment_public_id VARCHAR(255) NULL COMMENT 'Mã tệp trên dịch vụ lưu ảnh (để xóa)',
    status VARCHAR(20) NOT NULL DEFAULT 'pending' COMMENT 'pending_peer, pending, approved, rejected, peer_declined, cancelled',
    approved_by INT NULL COMMENT 'Người duyệt',
    approved_at DATETIME NULL,
    approver_note VARCHAR(255) NULL,
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,

    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_leave_request_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE SET NULL,
    FOREIGN KEY (leave_type_id) REFERENCES leave_types(id) ON DELETE RESTRICT,
    FOREIGN KEY (target_user_id) REFERENCES users(id) ON DELETE SET NULL,
    FOREIGN KEY (source_schedule_id) REFERENCES schedules(id) ON DELETE SET NULL,
    FOREIGN KEY (target_schedule_id) REFERENCES schedules(id) ON DELETE SET NULL,
    CONSTRAINT fk_leave_request_attendance FOREIGN KEY (attendance_log_id) REFERENCES attendance_logs(id) ON DELETE SET NULL,
    FOREIGN KEY (approved_by) REFERENCES users(id) ON DELETE SET NULL,
    INDEX idx_leave_user_status (user_id, status),
    INDEX idx_leave_branch_status (branch_id, status),
    INDEX idx_leave_target_status (target_user_id, status),
    INDEX idx_leave_approver (approved_by)
) ENGINE=InnoDB COMMENT='Bảng tiếp nhận và phê duyệt đơn từ';

-- 5.3. Quỹ ngày phép năm của nhân viên (Leave Balances)
CREATE TABLE leave_balances (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    year INT NOT NULL COMMENT 'Năm áp dụng (VD: 2026)',
    total_days DECIMAL(3, 1) NOT NULL DEFAULT 12.0 COMMENT 'Tổng số ngày phép tiêu chuẩn',
    used_days DECIMAL(3, 1) NOT NULL DEFAULT 0.0 COMMENT 'Số ngày phép đã sử dụng',
    remaining_days DECIMAL(3, 1) NOT NULL DEFAULT 12.0 COMMENT 'Số ngày phép còn lại',
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_user_leave_year (user_id, year),
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Quỹ ngày phép theo năm của từng nhân viên';

-- 5.4. Lịch sử điều chỉnh quỹ phép (Leave Balance Adjustments) — HR cộng / trừ thủ công kèm lý do (UC 5.5)
CREATE TABLE leave_balance_adjustments (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    year INT NOT NULL,
    delta_days DECIMAL(4, 1) NOT NULL COMMENT 'Số ngày cộng (dương) / trừ (âm) vào tổng quỹ phép',
    reason VARCHAR(255) NOT NULL,
    created_by INT NULL COMMENT 'Người điều chỉnh',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_leave_adjust_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_leave_adjust_creator FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL,
    INDEX idx_leave_adjust_user_year (user_id, year)
) ENGINE=InnoDB COMMENT='Lịch sử HR điều chỉnh quỹ phép năm';

-- =============================================================================
-- 6. NHÓM BẢNG QUẢN LÝ ĐẦU VIỆC THEO CA (SHIFT TASKS)
-- =============================================================================

-- 6.1. Danh mục đầu việc chuẩn theo ca (Shift Tasks) — mẫu checklist (UC 6.1)
CREATE TABLE shift_tasks (
    id INT AUTO_INCREMENT PRIMARY KEY,
    shift_id INT NOT NULL,
    branch_id INT NULL COMMENT 'NULL = áp dụng mọi chi nhánh xếp ca này; có giá trị = việc riêng của chi nhánh',
    position_id INT NULL COMMENT 'NULL = mọi nhân viên; có giá trị = chỉ giao cho nhân viên giữ chức vụ này',
    title VARCHAR(150) NOT NULL,
    description TEXT NULL,
    phase VARCHAR(10) NOT NULL DEFAULT 'during' COMMENT 'start: đầu ca, during: trong ca, end: cuối ca',
    sort_order INT NOT NULL DEFAULT 0 COMMENT 'Thứ tự trong cùng giai đoạn',
    is_mandatory TINYINT(1) NOT NULL DEFAULT 1 COMMENT '1: Bắt buộc hoàn thành trước khi hết ca',
    requires_photo TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: Phải chụp ảnh hiện trường khi tích hoàn thành',
    assign_mode VARCHAR(10) NOT NULL DEFAULT 'each' COMMENT 'each: mỗi người một bản; shared: làm chung, một người xong là cả ca xong',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE CASCADE,
    CONSTRAINT fk_shift_task_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE CASCADE,
    CONSTRAINT fk_shift_task_position FOREIGN KEY (position_id) REFERENCES positions(id) ON DELETE SET NULL,
    INDEX idx_shift_task_shift_branch (shift_id, branch_id)
) ENGINE=InnoDB COMMENT='Mẫu checklist công việc gắn theo từng loại ca';

-- 6.2. Phân công & Thực hiện checklist theo ca trực (Shift Task Assignments) — tự giao khi nhân viên check-in
CREATE TABLE shift_task_assignments (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    task_id INT NOT NULL,
    schedule_id BIGINT NOT NULL,
    assigned_to INT NOT NULL,
    is_completed TINYINT(1) NOT NULL DEFAULT 0,
    completed_at DATETIME NULL,
    completed_by INT NULL COMMENT 'Người đã bấm hoàn thành (việc làm chung có thể khác assigned_to)',
    proof_image_url VARCHAR(255) NULL COMMENT 'Ảnh chụp bằng chứng hoàn thành nhiệm vụ',
    proof_image_public_id VARCHAR(255) NULL COMMENT 'Mã ảnh trên dịch vụ lưu ảnh (để xóa khi bỏ tích)',
    note VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    FOREIGN KEY (task_id) REFERENCES shift_tasks(id) ON DELETE CASCADE,
    FOREIGN KEY (schedule_id) REFERENCES schedules(id) ON DELETE CASCADE,
    FOREIGN KEY (assigned_to) REFERENCES users(id) ON DELETE CASCADE,
    UNIQUE KEY uq_task_assignment (schedule_id, task_id),
    INDEX idx_task_schedule (schedule_id, is_completed)
) ENGINE=InnoDB COMMENT='Checklist công việc thực tế được giao trong ca trực';

-- =============================================================================
-- 7. NHÓM BẢNG TRUYỀN THÔNG NỘI BỘ & THÔNG BÁO (CHAT & NOTIFICATIONS)
-- =============================================================================

-- 7.1. Cuộc trò chuyện (Conversations)
CREATE TABLE conversations (
    id INT AUTO_INCREMENT PRIMARY KEY,
    type VARCHAR(20) NOT NULL DEFAULT 'direct' COMMENT 'direct, group',
    title VARCHAR(150) NULL COMMENT 'Tên nhóm chat nếu là group',
    branch_id INT NULL COMMENT 'Gắn với chi nhánh cụ thể (nếu là nhóm chat chi nhánh)',
    created_by INT NULL COMMENT 'Người tạo nhóm chat tùy chỉnh (quản trị nhóm, UC 7.2); NULL với chat 1-1 và nhóm chi nhánh',
    unique_key VARCHAR(60) NULL COMMENT 'direct:{id nhỏ}:{id lớn} hoặc branch:{id} — chống tạo trùng phòng chat',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE SET NULL,
    UNIQUE KEY uq_conversation_key (unique_key)
) ENGINE=InnoDB COMMENT='Phòng chat trực tiếp hoặc nhóm';

-- 7.2. Thành viên cuộc trò chuyện (Conversation Members)
CREATE TABLE conversation_members (
    conversation_id INT NOT NULL,
    user_id INT NOT NULL,
    joined_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    last_read_message_id BIGINT NOT NULL DEFAULT 0 COMMENT 'Tin nhắn mới nhất đã đọc — tin có id lớn hơn (của người khác) là chưa đọc',
    PRIMARY KEY (conversation_id, user_id),
    FOREIGN KEY (conversation_id) REFERENCES conversations(id) ON DELETE CASCADE,
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Thành viên tham gia phòng chat';

-- 7.3. Tin nhắn (Messages)
CREATE TABLE messages (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    conversation_id INT NOT NULL,
    sender_id INT NOT NULL,
    content TEXT NULL,
    image_url VARCHAR(255) NULL,
    image_public_id VARCHAR(255) NULL COMMENT 'Mã ảnh trên dịch vụ lưu ảnh (để xóa khi thu hồi tin nhắn)',
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    FOREIGN KEY (conversation_id) REFERENCES conversations(id) ON DELETE CASCADE,
    FOREIGN KEY (sender_id) REFERENCES users(id) ON DELETE CASCADE,
    INDEX idx_messages_conv_date (conversation_id, created_at),
    INDEX idx_messages_conv_id (conversation_id, id)
) ENGINE=InnoDB COMMENT='Tin nhắn nội bộ hỗ trợ SignalR realtime';

-- 7.4. Thông báo đẩy (Notifications)
CREATE TABLE notifications (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    title VARCHAR(150) NOT NULL,
    content TEXT NOT NULL,
    type VARCHAR(50) NOT NULL COMMENT 'attendance, leave_approval, leave_request, schedule_new, task_assigned',
    reference_id VARCHAR(50) NULL COMMENT 'Mã thực thể liên quan để điều hướng (theo type: mã lượt chấm công / mã đơn / ngày đầu của lịch / mã lịch)',
    is_read TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    INDEX idx_notifications_user_read (user_id, is_read, created_at)
) ENGINE=InnoDB COMMENT='Thông báo hệ thống gửi đến người dùng';

-- 7.5. Thiết bị nhận thông báo đẩy (User Push Tokens)
CREATE TABLE user_push_tokens (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    token VARCHAR(255) CHARACTER SET ascii COLLATE ascii_bin NOT NULL COMMENT 'Mã Expo Push của thiết bị',
    session_stamp VARCHAR(64) NOT NULL COMMENT 'Dấu phiên của lần đăng nhập đã đăng ký mã',
    last_registered_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT 'Lần ứng dụng đăng ký gần nhất',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY uq_push_token (token),
    INDEX idx_push_token_user (user_id, last_registered_at),
    CONSTRAINT fk_push_token_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Thiết bị nhận thông báo đẩy';

-- =============================================================================
-- 8. NHÓM BẢNG TỔNG HỢP CÔNG & LƯƠNG THÁNG (MONTHLY TIMESHEETS)
-- =============================================================================

-- 8.1. Bảng tổng hợp công & lương (Monthly Timesheets)
CREATE TABLE monthly_timesheets (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    branch_id INT NULL COMMENT 'Chi nhánh của nhân viên lúc tính — phạm vi xác nhận của Quản lý',
    month INT NOT NULL COMMENT 'Tháng (1 - 12)',
    year INT NOT NULL COMMENT 'Năm (YYYY)',
    standard_work_days DECIMAL(5, 2) NOT NULL DEFAULT 26.00 COMMENT 'Số ngày công tiêu chuẩn của tháng (system_settings)',

    scheduled_shifts INT NOT NULL DEFAULT 0 COMMENT 'Số ca đã công bố trong tháng',
    worked_shifts INT NOT NULL DEFAULT 0 COMMENT 'Số ca đã làm (check-in + check-out hợp lệ)',
    absent_shifts INT NOT NULL DEFAULT 0 COMMENT 'Số ca đã qua mà không chấm công',
    pending_logs INT NOT NULL DEFAULT 0 COMMENT 'Số lượt chấm công còn chờ duyệt (chưa tính công, chặn xác nhận)',
    rejected_logs INT NOT NULL DEFAULT 0 COMMENT 'Số lượt chấm công bị từ chối (không tính công)',
    missing_checkouts INT NOT NULL DEFAULT 0 COMMENT 'Số ca có check-in nhưng quá hạn mà chưa check-out (không tính công)',

    actual_work_days DECIMAL(6, 2) NOT NULL DEFAULT 0.00 COMMENT 'Ngày công thực tế = tổng hệ số công các ca đã làm, đã trừ công vi phạm',
    actual_work_hours DECIMAL(7, 2) NOT NULL DEFAULT 0.00 COMMENT 'Tổng giờ làm thực tế',
    total_late_minutes INT NOT NULL DEFAULT 0 COMMENT 'Tổng phút đi muộn vượt mức cho phép (đã trừ lượt được giải trình)',
    total_early_minutes INT NOT NULL DEFAULT 0 COMMENT 'Tổng phút về sớm vượt mức cho phép',
    violation_count INT NOT NULL DEFAULT 0 COMMENT 'Số lượt chấm công vi phạm giờ giấc',
    deducted_work_days DECIMAL(6, 2) NOT NULL DEFAULT 0.00 COMMENT 'Số công bị trừ do vi phạm',
    penalty_amount DECIMAL(12, 0) NOT NULL DEFAULT 0 COMMENT 'Tổng tiền phạt vi phạm (VNĐ)',
    total_overtime_hours DECIMAL(6, 2) NOT NULL DEFAULT 0.00 COMMENT 'Tổng giờ làm thêm OT (đơn đã duyệt)',
    paid_leave_days DECIMAL(6, 2) NOT NULL DEFAULT 0.00 COMMENT 'Số công nghỉ có lương (hệ số công của ca nghỉ)',
    unpaid_leave_days DECIMAL(6, 2) NOT NULL DEFAULT 0.00 COMMENT 'Số công nghỉ không lương',
    night_shifts INT NOT NULL DEFAULT 0 COMMENT 'Số ca đêm đã làm (phụ cấp ca đêm)',
    split_shift_days INT NOT NULL DEFAULT 0 COMMENT 'Số ngày làm ca gãy: 2 ca trở lên trong ngày không nối tiếp nhau (phụ cấp ca gãy)',
    calculated_salary DECIMAL(14, 2) NOT NULL DEFAULT 0.00 COMMENT 'Lương quy đổi tạm tính (Task 5.5)',

    status VARCHAR(20) NOT NULL DEFAULT 'draft' COMMENT 'draft: hệ thống tính, confirmed: Quản lý xác nhận, locked: HR khóa, finalized: đã chốt lương',
    calculated_at DATETIME NULL COMMENT 'Lần tính gần nhất',
    confirmed_by INT NULL,
    confirmed_at DATETIME NULL,
    locked_by INT NULL,
    locked_at DATETIME NULL,
    note VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,

    UNIQUE KEY uq_user_month_year (user_id, month, year),
    CONSTRAINT fk_timesheet_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_timesheet_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE SET NULL,
    CONSTRAINT fk_timesheet_confirmed_by FOREIGN KEY (confirmed_by) REFERENCES users(id) ON DELETE SET NULL,
    CONSTRAINT fk_timesheet_locked_by FOREIGN KEY (locked_by) REFERENCES users(id) ON DELETE SET NULL,
    INDEX idx_timesheet_month (year, month, status),
    INDEX idx_timesheet_branch_month (branch_id, year, month)
) ENGINE=InnoDB COMMENT='Bảng tổng hợp công tháng phục vụ chốt lương';


-- =============================================================================
-- 9. NHÓM BẢNG LƯƠNG (Task 5.4 – 5.5): phụ cấp, kỳ lương, phiếu lương
-- =============================================================================

-- 9.1. Danh mục phụ cấp (Allowances)
CREATE TABLE allowances (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(100) NOT NULL,
    basis VARCHAR(20) NOT NULL DEFAULT 'monthly' COMMENT 'Cách tính: monthly (cố định tháng), night_shift (mỗi ca đêm), split_day (mỗi ngày ca gãy)',
    amount DECIMAL(12, 0) NOT NULL DEFAULT 0 COMMENT 'Mức tiền mặc định (VNĐ) cho một đơn vị của basis',
    apply_to_all TINYINT(1) NOT NULL DEFAULT 0 COMMENT '1: mọi nhân viên đều được hưởng; 0: chỉ người được gán',
    is_active TINYINT(1) NOT NULL DEFAULT 1,
    description VARCHAR(255) NULL,
    is_deleted TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB COMMENT='Danh mục phụ cấp do HR cấu hình';

-- 9.2. Phụ cấp gán riêng cho nhân viên (User Allowances)
CREATE TABLE user_allowances (
    id INT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    allowance_id INT NOT NULL,
    amount DECIMAL(12, 0) NULL COMMENT 'Mức tiền riêng; NULL = dùng mức của danh mục',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_user_allowance (user_id, allowance_id),
    CONSTRAINT fk_user_allowance_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_user_allowance_allowance FOREIGN KEY (allowance_id) REFERENCES allowances(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Phụ cấp gán riêng cho từng nhân viên (có thể ghi đè mức tiền)';

-- 9.3. Kỳ lương (Payroll Periods)
CREATE TABLE payroll_periods (
    id INT AUTO_INCREMENT PRIMARY KEY,
    month TINYINT NOT NULL,
    year SMALLINT NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'draft' COMMENT 'draft: tính lại được; finalized: đã chốt',
    standard_work_days DECIMAL(5, 2) NOT NULL DEFAULT 26.00 COMMENT 'Số công chuẩn tại lúc tính',
    overtime_multiplier DECIMAL(4, 2) NOT NULL DEFAULT 1.50 COMMENT 'Hệ số OT tại lúc tính',
    employee_count INT NOT NULL DEFAULT 0,
    total_net DECIMAL(16, 0) NOT NULL DEFAULT 0 COMMENT 'Tổng thực nhận của kỳ',
    calculated_at DATETIME NULL,
    created_by INT NULL,
    finalized_by INT NULL,
    finalized_at DATETIME NULL,
    note VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_payroll_period (year, month),
    CONSTRAINT fk_period_created_by FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL,
    CONSTRAINT fk_period_finalized_by FOREIGN KEY (finalized_by) REFERENCES users(id) ON DELETE SET NULL
) ENGINE=InnoDB COMMENT='Kỳ lương tháng';

-- 9.4. Phiếu lương (Payslips)
CREATE TABLE payslips (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    period_id INT NOT NULL,
    user_id INT NOT NULL,
    branch_id INT NULL,
    timesheet_id BIGINT NULL,
    employment_type VARCHAR(20) NOT NULL DEFAULT 'full_time',
    base_salary DECIMAL(14, 0) NOT NULL DEFAULT 0 COMMENT 'Lương cơ bản tháng tại lúc tính',
    hourly_rate DECIMAL(12, 2) NOT NULL DEFAULT 0 COMMENT 'Đơn giá giờ tại lúc tính',
    standard_work_days DECIMAL(5, 2) NOT NULL DEFAULT 0,
    work_days DECIMAL(6, 2) NOT NULL DEFAULT 0,
    work_hours DECIMAL(7, 2) NOT NULL DEFAULT 0,
    overtime_hours DECIMAL(7, 2) NOT NULL DEFAULT 0,
    basic_pay DECIMAL(14, 0) NOT NULL DEFAULT 0 COMMENT 'Lương theo công thực tế',
    allowance_total DECIMAL(14, 0) NOT NULL DEFAULT 0,
    overtime_pay DECIMAL(14, 0) NOT NULL DEFAULT 0,
    penalty_total DECIMAL(14, 0) NOT NULL DEFAULT 0 COMMENT 'Tổng tiền phạt (số dương)',
    net_pay DECIMAL(14, 0) NOT NULL DEFAULT 0 COMMENT 'Thực nhận = lương + phụ cấp + OT - phạt',
    status VARCHAR(20) NOT NULL DEFAULT 'draft' COMMENT 'draft: chưa gửi; sent: đã gửi nhân viên',
    sent_at DATETIME NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NULL ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uq_payslip_period_user (period_id, user_id),
    CONSTRAINT fk_payslip_period FOREIGN KEY (period_id) REFERENCES payroll_periods(id) ON DELETE CASCADE,
    CONSTRAINT fk_payslip_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_payslip_branch FOREIGN KEY (branch_id) REFERENCES branches(id) ON DELETE SET NULL,
    CONSTRAINT fk_payslip_timesheet FOREIGN KEY (timesheet_id) REFERENCES monthly_timesheets(id) ON DELETE SET NULL,
    INDEX idx_payslip_user (user_id, period_id)
) ENGINE=InnoDB COMMENT='Phiếu lương của một nhân viên trong kỳ (ảnh chụp số liệu lúc tính)';

-- 9.5. Dòng chi tiết của phiếu lương (Payslip Items)
CREATE TABLE payslip_items (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    payslip_id BIGINT NOT NULL,
    kind VARCHAR(20) NOT NULL COMMENT 'basic, allowance, overtime, penalty, adjustment',
    name VARCHAR(100) NOT NULL,
    quantity DECIMAL(10, 2) NOT NULL DEFAULT 1,
    unit_amount DECIMAL(14, 2) NOT NULL DEFAULT 0,
    amount DECIMAL(14, 0) NOT NULL DEFAULT 0 COMMENT 'Thành tiền; khoản trừ là số âm',
    note VARCHAR(255) NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_payslip_item_payslip FOREIGN KEY (payslip_id) REFERENCES payslips(id) ON DELETE CASCADE,
    INDEX idx_payslip_items (payslip_id, kind)
) ENGINE=InnoDB COMMENT='Từng khoản trên phiếu lương';

-- =============================================================================
-- 10. NHÓM BẢNG TRỢ LÝ AI & PHÂN TÍCH (Task 7.1 – 7.4)
-- =============================================================================

-- Hội thoại với trợ lý (mỗi người một danh sách riêng)
CREATE TABLE assistant_conversations (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    title VARCHAR(200) NOT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    updated_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_asst_conv_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    INDEX idx_asst_conv_user (user_id, updated_at)
) ENGINE=InnoDB COMMENT='Hội thoại với Trợ lý nhân sự AI';

-- Tin nhắn; role = user | assistant. tool_trace = JSON các công cụ đã gọi (kiểm toán); draft_ids = các bản nháp đi kèm
CREATE TABLE assistant_messages (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    conversation_id BIGINT NOT NULL,
    role VARCHAR(20) NOT NULL,
    content TEXT NOT NULL,
    tool_trace MEDIUMTEXT NULL,
    draft_ids VARCHAR(600) NULL COMMENT 'Danh sách GUID bản nháp, cách nhau bởi dấu phẩy',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_asst_msg_conv FOREIGN KEY (conversation_id) REFERENCES assistant_conversations(id) ON DELETE CASCADE,
    INDEX idx_asst_msg_conv (conversation_id, id),
    INDEX idx_asst_msg_created (created_at)
) ENGINE=InnoDB COMMENT='Tin nhắn hội thoại với Trợ lý AI; cũng dùng đếm số câu hỏi mỗi ngày (giới hạn chi phí)';

-- Bản nháp đơn do trợ lý soạn — chỉ thành đơn thật (leave_requests) khi nhân viên xác nhận
CREATE TABLE assistant_drafts (
    id CHAR(36) PRIMARY KEY,
    conversation_id BIGINT NULL,
    user_id INT NOT NULL,
    status VARCHAR(20) NOT NULL DEFAULT 'pending' COMMENT 'pending, confirmed, cancelled, expired',
    card_json MEDIUMTEXT NOT NULL COMMENT 'Nội dung thẻ xác nhận hiển thị cho người dùng',
    submission_json MEDIUMTEXT NOT NULL COMMENT 'Dữ liệu đơn sẽ gửi khi xác nhận',
    request_id INT NULL COMMENT 'leave_requests.id sau khi xác nhận',
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    expires_at DATETIME NOT NULL,
    CONSTRAINT fk_asst_draft_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_asst_draft_conv FOREIGN KEY (conversation_id) REFERENCES assistant_conversations(id) ON DELETE SET NULL,
    INDEX idx_asst_draft_user (user_id, status)
) ENGINE=InnoDB COMMENT='Bản nháp đơn từ do Trợ lý AI tạo';

-- Điểm nguy cơ nghỉ việc hằng tuần (mỗi nhân viên một dòng mỗi tuần)
CREATE TABLE attrition_risk_snapshots (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    user_id INT NOT NULL,
    week_start DATE NOT NULL COMMENT 'Thứ Hai của tuần chấm điểm; cửa sổ gần = 2 tuần ngay trước ngày này',
    score INT NOT NULL COMMENT '0–100',
    risk_level VARCHAR(10) NOT NULL COMMENT 'low, medium, high',
    data_sufficient TINYINT(1) NOT NULL DEFAULT 1 COMMENT '0: chưa đủ dữ liệu để kết luận (nhân viên mới)',
    previous_score INT NULL COMMENT 'Điểm tuần trước, để hiện xu hướng',
    reasons_json TEXT NOT NULL COMMENT 'Danh sách lý do (tiếng Việt)',
    signals_json MEDIUMTEXT NOT NULL COMMENT 'Chi tiết từng tín hiệu: giá trị gần/nền, điểm con, trọng số',
    computed_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_attrition_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    UNIQUE KEY uq_attrition_user_week (user_id, week_start),
    INDEX idx_attrition_week (week_start, score)
) ENGINE=InnoDB COMMENT='Điểm nguy cơ nghỉ việc có giải thích — tín hiệu tham khảo cho Quản lý, không dùng để kỷ luật';
