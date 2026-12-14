<div align="center">

# OpenKey Studio

**Bộ gõ tiếng Việt thế hệ mới cho Windows & Giả lập Android (LDPlayer, Nox, MuMuPlayer, BlueStacks, MEmu)**

[![Windows x64](https://img.shields.io/badge/Windows-10%2F11%20x64-0B63CE?style=flat-square&logo=windows)](https://github.com/lowji194/openkey-studio/releases)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WPF-512BD4?style=flat-square)](https://dotnet.microsoft.com/)
[![Emulators](https://img.shields.io/badge/Gi%E1%BA%A3%20l%E1%BA%ADp-LDPlayer%20%7C%20Nox%20%7C%20MuMu%20%7C%20BlueStacks%20%7C%20MEmu-10B981?style=flat-square)](#-c%C3%A0i-%C4%91%E1%BA%B7t-tr%C3%AAn-gi%E1%BA%A3-l%E1%BA%ADp-android)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue?style=flat-square)](LICENSE)

</div>

**OpenKey Studio** là bộ gõ tiếng Việt mã nguồn mở giao diện **macOS Pastel Glass**, kết hợp nhân xử lý tiếng Việt C++ của **OpenKey** (`tuyenvm/OpenKey`) với **cầu nối socket đồng bộ 1 kênh (`tcp:28991`)** trực tiếp vào giả lập Android — giải quyết triệt để tình trạng rớt chữ, mất dấu, kẹt ký tự khi gõ nhanh ở **LDPlayer / Nox / MuMu / BlueStacks / MEmu** (`lamf`, `vaaof`, `trươnfg`, `đươcj`...).

---

## Tính năng nổi bật

- **Cầu nối Giả lập 1 kênh không rớt chữ:** Chặn phím thô trước khi giả lập tự xử lý lệch nhịp `Backspace`, đóng gói lệnh xóa + chèn text theo chuẩn `InputConnection` trong một transaction nguyên tử.
- **Hỗ trợ đa giả lập:** Tự nhận diện cửa sổ active và công cụ ADB của **LDPlayer, NoxPlayer, MuMuPlayer, BlueStacks, MEmu**; tích hợp sẵn nút **Cài & Bật bàn phím 1 chạm** ngay trong app.
- **Dán nhanh tức thì (`Ctrl+V`):** Dán văn bản tiếng Việt từ clipboard Windows thẳng vào giả lập qua kênh socket, không cần dán qua trung gian.
- **Tự sửa chính tả thông minh (6.605 âm tiết chuẩn):**
  - Tự viết hoa đầu câu sau dấu `.`, `?`, `!`, xuống dòng hoặc khi bấm vào ô nhập mới.
  - Bấm đúp `Space` tự tạo dấu chấm và khoảng trắng (`. `).
  - Tự sửa lỗi đảo phím Telex (`khôgn` → `không`, `cugnx` → `cũng`, `thahfn` → `thành`), đặt sai dấu thanh (`trưòng` → `trường`, `qủa` → `quả`), lặp phím (`làmm` → `làm`), trượt phím kề QWERTY (`khômg` → `không`) mà không đụng vào từ tiếng Anh hay viết tắt chat (`ko`, `dc`, `rùi`).
- **Trường hợp đặc biệt theo ứng dụng:** Tự động ép chế độ `EN` / `VI` / `Bỏ qua bộ gõ` cho từng game hoặc ứng dụng bạn chọn (nhận diện được cả tiến trình quyền Administrator và lưu bền vững biểu tượng `.exe`).
- **Sao lưu & Đồng bộ tự động:** Tự động nhận diện thư mục **Google Drive / DriveSync / OneDrive / Dropbox** sẵn có trên máy để sao lưu tức thì cài đặt, gõ tắt & ngoại lệ khi có thay đổi và tự khôi phục khi cài lên máy mới (không cần cấu hình phức tạp hay xuất tệp thủ công).
- **Gõ tắt linh hoạt:** Hoạt động ở cả hai chế độ `VI` và `EN`, xuất nguyên văn đúng như nội dung bạn khai báo.
- **Biểu tượng khay hệ thống trực quan:** Hiển thị chữ `V` / `E` sắc nét quen thuộc và **tự phát hào quang xanh ngọc** khi giả lập đang mở ô nhập chữ.

---

## Cài đặt nhanh

Tải gói phát hành mới nhất tại trang **[GitHub Releases](https://github.com/lowji194/openkey-studio/releases)**:

| Tệp phát hành | Công dụng |
| --- | --- |
| `OpenKeyStudio-v1.0.0-win-x64.zip` | Ứng dụng Windows chính (bản chạy ngay, kèm trình cài `CaiDat-OpenKeyStudio.bat` và bộ cài cho giả lập) |
| `LdVnIme-v1.0.0.apk` | Tệp bàn phím Android độc lập nếu muốn cài thủ công vào giả lập / điện thoại |
| `OpenKeyStudio-Magisk-IME-v1.0.0.zip` | Module Magisk tự động bật & chọn `LD VN IME` khi khởi động lại giả lập có Root |

### Hướng dẫn nhanh
1. Giải nén **`OpenKeyStudio-v1.0.0-win-x64.zip`** và chạy **`CaiDat-OpenKeyStudio.bat`** (hoặc chạy thẳng `OpenKeyStudio.exe`).
2. Mở giả lập Android (**LDPlayer / Nox / MuMuPlayer / BlueStacks / MEmu** — với BlueStacks nhớ bật *ADB* trong Settings).
3. Trong **OpenKey Studio** → tab **Giả lập** → bấm **Cài & Bật bàn phím vào giả lập**.
4. Xem hướng dẫn chi tiết từng bước (bao gồm cài APK thủ công & flash Module Magisk) tại **[docs/HUONG-DAN-CAI-DAT.md](docs/HUONG-DAN-CAI-DAT.md)**.

---

## Cấu trúc mã nguồn

- `openkey-studio/`: Ứng dụng Windows (.NET 8 WPF), giao diện macOS Pastel Glass, Global Keyboard Hook, AutoCorrect, Multi-Emulator ADB Bridge và C++ `OpenKeyEngine.dll`.
- `android-ime/`: Mã nguồn Android InputMethodService (`com.ldvn.ime/.LdVnImeService`) + `build-apk.ps1` + `LdVnIme.apk`.
- `magisk-module/`: Mã nguồn Module Magisk chuẩn flash trực tiếp trong Magisk Manager.
- `scripts/`: Script PowerShell & Batch cài đặt OpenKey Studio lên Windows và cài nhanh IME cho giả lập.
- `tests/`: Bộ kiểm thử đơn vị (`AutoCorrectTests`, `NativeEngineTests`, `TelexTests`).
- `docs/`: Tài liệu hướng dẫn cài đặt chi tiết.

---

## Tự biên dịch từ mã nguồn

Yêu cầu: Windows x64, **.NET 8 SDK**, **MinGW-w64 / w64devkit (`g++`)** (nếu build lại C++ DLL), **Android SDK + JDK 8+** (nếu build lại APK).

```powershell
# 1. (Tùy chọn) Biên dịch lại OpenKeyEngine.dll
.\openkey-studio\native\build-dll.ps1

# 2. (Tùy chọn) Biên dịch lại LdVnIme.apk (cần ANDROID_HOME)
.\android-ime\build-apk.ps1

# 3. Biên dịch & chạy kiểm thử OpenKey Studio
dotnet build .\openkey-studio\OpenKeyStudio.csproj -c Release
dotnet run --project .\tests\AutoCorrectTests\AutoCorrectTests.csproj -c Release
dotnet run --project .\tests\NativeEngineTests\NativeEngineTests.csproj -c Release
```

---

## Ghi nhận & Bản quyền

- Nhân xử lý tiếng Việt C++ trong `openkey-studio/native/engine/` được kế thừa từ dự án mã nguồn mở **[tuyenvm/OpenKey](https://github.com/tuyenvm/OpenKey)** (GPL-3.0).
- Từ điển âm tiết tiếng Việt chuẩn `openkey-studio/Assets/vi_syllables.txt` trích lọc từ từ điển mã nguồn mở **[LibreOffice Vietnamese Hunspell (`vi_VN.dic`)](https://github.com/LibreOffice/dictionaries)**.
- Dự án phát hành theo giấy phép **GNU General Public License v3.0** ([LICENSE](LICENSE)).

---

## Ủng hộ phát triển

<div align="center">

<a href="https://theloi.io.vn/pay/"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/header-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/header-light.svg?lang=vi" alt="Ủng hộ phát triển mã nguồn mở" width="100%"></picture></a>

<a href="https://theloi.io.vn/pay/?tier=banh-mi"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/banh-mi-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/banh-mi-light.svg?lang=vi" alt="Mời cái bánh mì – 10.000đ" width="48%"></picture></a>
<a href="https://theloi.io.vn/pay/?tier=ca-phe"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/ca-phe-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/ca-phe-light.svg?lang=vi" alt="Mời cốc cà phê – 25.000đ" width="48%"></picture></a>

<a href="https://theloi.io.vn/pay/?tier=pho"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/pho-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/pho-light.svg?lang=vi" alt="Mời bát phở – 50.000đ" width="48%"></picture></a>
<a href="https://theloi.io.vn/pay/?tier=bua-an"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/bua-an-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/bua-an-light.svg?lang=vi" alt="Mời bữa ăn ngon – 100.000đ" width="48%"></picture></a>

<a href="https://theloi.io.vn/pay/?tier=tuy-tam"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/tuy-tam-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/tuy-tam-light.svg?lang=vi" alt="Ủng hộ tùy tâm" width="48%"></picture></a>

<a href="https://theloi.io.vn/pay/"><picture><source media="(prefers-color-scheme: dark)" srcset="https://theloi.io.vn/pay/embed/footer-dark.svg?lang=vi"><img src="https://theloi.io.vn/pay/embed/footer-light.svg?lang=vi" alt="VietQR, PayPal và USDT" width="100%"></picture></a>

</div>
