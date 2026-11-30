-- =====================================================================
-- Migration 020 — Thông báo đẩy khi ứng dụng đóng: mã thiết bị nhận thông báo của người dùng
--   user_push_tokens : mỗi điện thoại một mã Expo Push; đăng nhập trên máy đó thì mã thuộc về người đang đăng nhập.
--                      session_stamp = dấu phiên lúc đăng ký: đổi mật khẩu, khóa tài khoản, đổi chi nhánh / vai trò thì
--                      máy đó thôi nhận cho tới khi đăng nhập lại.
--
-- CHẠY LẠI AN TOÀN. Phải chạy TRƯỚC khi đưa mã mới lên máy chủ. Xem docs/DEPLOY.md.
-- =====================================================================
USE flexiwork_db;

CREATE TABLE IF NOT EXISTS user_push_tokens (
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

-- ---------------------------------------------------------------- kiểm tra
SELECT COUNT(*) AS co_bang_user_push_tokens_1
FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name = 'user_push_tokens';
