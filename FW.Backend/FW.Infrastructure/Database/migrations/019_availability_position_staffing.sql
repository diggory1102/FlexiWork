-- =====================================================================
-- Migration 019 — Tự phân ca (bước 1): lịch rảnh, định biên theo vị trí, chức vụ kiêm nhiệm, vị trí trên từng ca đã xếp
--   availability_weeks          : nhân viên ĐÃ NỘP lịch rảnh của tuần nào (nộp mà không chọn ca nào = báo bận cả tuần,
--                                 khác với chưa nộp)
--   availability_slots          : các ô (ngày, ca) người đó làm được trong tuần đã nộp
--   shift_position_requirements : mỗi ca của chi nhánh cần bao nhiêu người cho từng chức vụ; mặc định hoặc ngoại lệ theo thứ / ngày
--   user_secondary_positions    : chức vụ kiêm nhiệm (làm thay được) ngoài chức vụ chính users.position_id
--   schedules.position_id       : vị trí người đó đứng trong ca; NULL = theo chức vụ chính (lịch cũ giữ nguyên cách hiểu này)
--   system_settings             : hạn đăng ký lịch rảnh và giới hạn khi tự phân ca (thiếu dòng nào thì ứng dụng dùng mặc định)
--
-- Khóa ngoại của bảng mới nằm ngay trong CREATE TABLE; cột mới của schedules không thêm khóa ngoại bằng ALTER
-- (TiDB không cho ở mọi phiên bản; ứng dụng tự kiểm tra).
-- CHẠY LẠI AN TOÀN. Phải chạy TRƯỚC khi đưa mã mới lên máy chủ. Xem docs/DEPLOY.md.
-- =====================================================================
USE flexiwork_db;

CREATE TABLE IF NOT EXISTS availability_weeks (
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

CREATE TABLE IF NOT EXISTS availability_slots (
    week_id BIGINT NOT NULL,
    work_date DATE NOT NULL,
    shift_id INT NOT NULL,
    PRIMARY KEY (week_id, work_date, shift_id),
    CONSTRAINT fk_availability_slot_week FOREIGN KEY (week_id) REFERENCES availability_weeks(id) ON DELETE CASCADE,
    CONSTRAINT fk_availability_slot_shift FOREIGN KEY (shift_id) REFERENCES shifts(id) ON DELETE CASCADE
) ENGINE=InnoDB COMMENT='Các ca nhân viên làm được trong tuần đã nộp lịch rảnh';

CREATE TABLE IF NOT EXISTS shift_position_requirements (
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

CREATE TABLE IF NOT EXISTS user_secondary_positions (
    user_id INT NOT NULL,
    position_id INT NOT NULL,
    created_by INT NULL,
    created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    PRIMARY KEY (user_id, position_id),
    CONSTRAINT fk_secondary_position_user FOREIGN KEY (user_id) REFERENCES users(id) ON DELETE CASCADE,
    CONSTRAINT fk_secondary_position_position FOREIGN KEY (position_id) REFERENCES positions(id) ON DELETE CASCADE,
    CONSTRAINT fk_secondary_position_creator FOREIGN KEY (created_by) REFERENCES users(id) ON DELETE SET NULL
) ENGINE=InnoDB COMMENT='Chức vụ kiêm nhiệm của nhân viên';

SET @step = IF((SELECT COUNT(*) FROM information_schema.columns WHERE table_schema = DATABASE() AND table_name = 'schedules' AND column_name = 'position_id') = 0,
    'ALTER TABLE schedules ADD COLUMN position_id INT NULL COMMENT ''Vị trí đứng trong ca; NULL = theo chức vụ chính'' AFTER branch_id',
    'SELECT ''schedules.position_id: đã có — bỏ qua'' AS thong_bao');
PREPARE migration_step FROM @step; EXECUTE migration_step; DEALLOCATE PREPARE migration_step;

-- Chỉ thêm khi chưa có, không ghi đè giá trị đã sửa
INSERT INTO system_settings (setting_key, setting_value, description) VALUES
('availability_deadline_day', '4', 'Hạn đăng ký lịch rảnh cho tuần sau: thứ trong tuần (1 = Thứ Hai … 7 = Chủ nhật)'),
('availability_deadline_time', '12:00', 'Hạn đăng ký lịch rảnh cho tuần sau: giờ HH:mm'),
('schedule_max_shifts_per_day', '1', 'Tự phân ca: số ca tối đa mỗi người mỗi ngày'),
('schedule_part_time_max_weekly_hours', '40', 'Tự phân ca: số giờ tối đa mỗi tuần của nhân viên bán thời gian'),
('schedule_min_rest_hours', '8', 'Tự phân ca: số giờ nghỉ tối thiểu giữa hai ca')
ON DUPLICATE KEY UPDATE setting_key = setting_key;

-- ---------------------------------------------------------------- kiểm tra
SELECT
    (SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE()
       AND table_name IN ('availability_weeks', 'availability_slots', 'shift_position_requirements', 'user_secondary_positions')) AS co_4_bang_1,
    (SELECT COUNT(*) FROM information_schema.columns
     WHERE table_schema = DATABASE() AND table_name = 'schedules' AND column_name = 'position_id') AS co_position_id_1,
    (SELECT COUNT(*) FROM system_settings WHERE setting_key IN ('availability_deadline_day', 'availability_deadline_time',
       'schedule_max_shifts_per_day', 'schedule_part_time_max_weekly_hours', 'schedule_min_rest_hours')) AS co_5_cai_dat_1;
