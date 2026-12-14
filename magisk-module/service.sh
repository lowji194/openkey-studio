#!/system/bin/sh
# Wait for Android PackageManager & InputMethodManagerService to finish booting
until [ "$(getprop sys.boot_completed)" = "1" ]; do
  sleep 2
done
sleep 5
ime enable com.ldvn.ime/.LdVnImeService >/dev/null 2>&1
ime set com.ldvn.ime/.LdVnImeService >/dev/null 2>&1
