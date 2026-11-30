const fs = require('fs');
const path = require('path');

/**
 * Bổ sung cho app.json: cấu hình Firebase của thông báo đẩy. google-services.json không nằm trong git (repo công khai):
 * máy phát triển đọc file đặt cạnh app.json, bản build trên EAS nhận qua biến môi trường dạng file GOOGLE_SERVICES_JSON.
 */
module.exports = ({ config }) => {
  const file = process.env.GOOGLE_SERVICES_JSON ?? path.join(__dirname, 'google-services.json');
  if (fs.existsSync(file)) {
    return { ...config, android: { ...config.android, googleServicesFile: process.env.GOOGLE_SERVICES_JSON ?? './google-services.json' } };
  }
  // Dừng sớm trên máy build: APK thiếu file này vẫn cài được nhưng không bao giờ nhận được thông báo đẩy
  if (process.env.EAS_BUILD === 'true' && process.env.EAS_BUILD_PLATFORM === 'android') {
    throw new Error('Thiếu google-services.json: tạo biến môi trường dạng file GOOGLE_SERVICES_JSON trên EAS (docs/DEPLOY.md).');
  }
  return config;
};
