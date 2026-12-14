# Hướng dẫn cài đặt OpenKey Studio

Tài liệu hướng dẫn chi tiết cách cài đặt và sử dụng **OpenKey Studio** trên Windows và các trình giả lập Android (**LDPlayer, NoxPlayer, MuMuPlayer, BlueStacks, MEmu**).

---

## 1. Cài đặt trên Windows

### Cách A: Cài tự động (Khuyên dùng)
1. Tải gói `OpenKeyStudio-v1.0.0-win-x64.zip` từ mục **Releases**.
2. Giải nén ra một thư mục bất kỳ.
3. Chạy tệp **`CaiDat-OpenKeyStudio.bat`**:
   - Tự động cài vào `%LocalAppData%\Programs\OpenKeyStudio`.
   - Tạo biểu tượng **OpenKey Studio** trên Desktop và Start Menu.
   - Tự khởi chạy ứng dụng xuống khay hệ thống.

### Cách B: Chạy di động (Portable)
- Giải nén `OpenKeyStudio-v1.0.0-win-x64.zip` và chạy thẳng **`OpenKeyStudio.exe`**.

> **Lưu ý về game chạy quyền Quản trị viên (Administrator):**
> Nếu bạn chơi game chạy dưới quyền Administrator (ví dụ một số game cũ hoặc game có anticheat), hãy chuột phải vào `OpenKeyStudio.exe` → **Run as administrator** để Windows cho phép gửi phím và đổi chữ tiếng Việt trong cửa sổ đó.

---

## 2. Cài đặt bàn phím cho Giả lập Android

**OpenKey Studio** giao tiếp với giả lập qua 1 kênh socket đồng bộ (`tcp:28991`), giúp xóa dấu và bỏ dấu chuẩn 100% ở tốc độ gõ nhanh mà không bị rớt chữ (`laà`, `vâậ`) như bàn phím vật lý mặc định.

### Cách 1: Cài tự động 1 chạm ngay trong ứng dụng (Dễ nhất)
1. Mở **giả lập** của bạn lên màn hình chính.
   - **LDPlayer / Nox / MuMuPlayer / MEmu:** thường đã bật sẵn ADB.
   - **BlueStacks:** vào *Settings → Advanced* → bật **Android Debug Bridge (ADB)**.
2. Mở **OpenKey Studio** → chọn tab **Giả lập**.
3. Kiểm tra đã tích **Tự động phát hiện giả lập & công cụ ADB đang chạy**.
4. Bấm **Quét giả lập** (nếu cần) rồi bấm **Cài & Bật bàn phím vào giả lập**.
5. Khi màn hình hiện `Đã cài đặt và bật bàn phím tiếng Việt cho ...`, bấm thử vào ô tìm kiếm/chat trong giả lập:
   - Biểu tượng **`V`** ở khay hệ thống Windows sẽ **phát hào quang xanh ngọc** báo hiệu giả lập đang nhận khung nhập chữ.
   - Bạn có thể gõ tiếng Việt bình thường và nhấn **`Ctrl+V`** để dán nhanh tức thì từ máy tính vào giả lập.

### Cách 2: Cài bằng tệp APK thủ công
1. Tải **`LdVnIme-v1.0.0.apk`** từ trang Releases.
2. Kéo thả tệp `.apk` trực tiếp vào cửa sổ giả lập để cài đặt.
3. Vào **Cài đặt (Settings) → Hệ thống / Ngôn ngữ & Nhập liệu → Bàn phím ảo → Quản lý bàn phím**, bật **`LD VN IME`** và chọn làm bàn phím mặc định.

### Cách 3: Dùng script cài đặt hàng loạt qua ADB
Chạy **`CaiDat-BanPhim-GiaLap.bat`** (hoặc `powershell -ExecutionPolicy Bypass -File scripts\Install-Emulator-IME.ps1`): tự tìm giả lập đang mở, cài APK và chọn làm IME mặc định.

---

## 3. Cài Module Magisk (Tùy chọn cho giả lập có Root)

Một số bản ROM giả lập (như LDPlayer) có thể đặt lại bàn phím mặc định sau khi khởi động lại máy ảo. Để giữ **`LD VN IME`** luôn được bật tự động sau mỗi lần reboot:

1. Tải **`OpenKeyStudio-Magisk-IME-v1.0.0.zip`** từ trang Releases.
2. Mở ứng dụng **Magisk** bên trong giả lập → tab **Mô-đun (Modules)** → **Cài đặt từ bộ nhớ (Install from storage)**.
3. Chọn tệp `OpenKeyStudio-Magisk-IME-v1.0.0.zip` → khởi động lại giả lập.
4. *(Hoặc nếu đã bật Root & ADB, chạy: `powershell -File scripts\Install-Emulator-IME.ps1 -InstallMagiskModule`)*

*Lưu ý: Trên giả lập **không root** (ví dụ MuMu/BlueStacks mặc định), OpenKey Studio vẫn tự gọi `ime enable / ime set` qua ADB mỗi khi kết nối, nên sau lần cài APK đầu tiên bạn không cần root vẫn dùng bình thường.*

---

## 4. Bảng cổng ADB tham khảo theo từng giả lập

| Giả lập | Tiến trình nhận diện | Công cụ ADB | Cổng mặc định |
| --- | --- | --- | --- |
| **LDPlayer** | `dnplayer.exe` | `adb.exe` | `emulator-5554` / `5555` |
| **NoxPlayer** | `Nox.exe`, `NoxVMHandle.exe` | `nox_adb.exe`, `adb.exe` | `127.0.0.1:62001` |
| **MuMuPlayer** | `MuMuPlayer.exe`, `MuMuNxDevice.exe` | `adb.exe` | `127.0.0.1:16384` / `7555` |
| **BlueStacks** | `HD-Player.exe` | `HD-Adb.exe`, `adb.exe` | `127.0.0.1:5555` |
| **MEmu** | `MEmu.exe` | `adb.exe` | `127.0.0.1:21503` |
