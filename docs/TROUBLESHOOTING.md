# عیب‌یابی آریا

## در VS Code فقط پروژه افزونه دیده می‌شود

اطمینان حاصل کنید شاخه `contractor-management-system` را دریافت کرده‌اید. در نسخه فعلی این شاخه فایل‌های آریا در ریشه قرار دارند. اگر هنوز ریشه مخزن قدیمی را باز کرده‌اید، شاخه را عوض و Pull کنید:

```powershell
git fetch origin
git switch contractor-management-system
git pull origin contractor-management-system
```

## دستور dotnet شناخته نمی‌شود

.NET 10 SDK را نصب کنید، VS Code را کامل ببندید و دوباره باز کنید. سپس:

```powershell
dotnet --info
```

## Docker در دسترس نیست

Docker Desktop را اجرا کنید و مطمئن شوید Engine در وضعیت Running است:

```powershell
docker version
docker compose version
```

## API به دیتابیس متصل نمی‌شود

- وضعیت سرویس‌ها را با `docker compose ps` ببینید.
- لاگ API را با `docker compose logs -f api` بررسی کنید.
- مقدار `IRP_DB_PASSWORD` در فایل محلی `.env` باید با تنظیم Compose سازگار باشد.
- کلید JWT باید حداقل ۳۲ کاراکتر تصادفی باشد و با مقدار placeholder شروع نشود.
- برای اجرای مستقیم API، مقدار `ConnectionStrings__Irp` و `Jwt__SigningKey` را از طریق متغیر محیطی تنظیم کنید.

## صفحه سفید یا رابط بارگذاری‌نشده

ابتدا لاگ API را بررسی کنید و در مرورگر DevTools را باز کنید. پاسخ `/health/ready` را بررسی کنید. خطاهای JavaScript و درخواست‌های API ناموفق را با زمان و شناسه درخواست در ثبت کیفیت گزارش کنید.

## دسکتاپ باز نمی‌شود

- وجود سرویس PostgreSQL و فایل `%ProgramData%\AryaContractorManagement\database.json` را بررسی کنید.
- WebView2 Runtime باید نصب باشد.
- فایل‌های API محلی باید در پوشه `LocalServer` کنار برنامه نصب شده باشند.
- گزارش‌های تشخیصی محلی را از دکمه «خطایابی آنلاین» یا پوشه داده کاربر بررسی کنید.

## خطای دسترسی Git

در VS Code از Accounts به GitHub وارد شوید. برای push مطمئن شوید دسترسی نوشتن مخزن دارید و شاخه محافظت‌شده نیست. تغییرات را در شاخه کاری و Pull Request ارسال کنید.
