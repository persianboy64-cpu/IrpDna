# تست و اعتبارسنجی

## اعتبارسنجی رابط وب

از ریشه مخزن:

```powershell
node scripts/validate-web.js src/IRP.Api/wwwroot/index.html
node --check src/IRP.Api/wwwroot/sw.js
node scripts/validate-offline-queue.js src/IRP.Api/wwwroot/sw.js
```

## ساخت و تست .NET

```powershell
dotnet restore src/IRP.Api/IRP.Api.csproj
dotnet build src/IRP.Api/IRP.Api.csproj -c Release
dotnet build src/IRP.Desktop/IRP.Desktop.csproj -c Release
dotnet build src/IRP.Diagnostics.Cloud/IRP.Diagnostics.Cloud.csproj -c Release
dotnet build src/IRP.Bootstrapper/IRP.Bootstrapper.csproj -c Release
```

## تست PostgreSQL ویندوز

Workflow ویندوز باید PostgreSQL را provision کند، API محلی را publish کند و اسکریپت زیر را اجرا کند:

`scripts/smoke-test-offline.ps1`

این تست مسیر ورود مدیر، نقش‌ها، عملیات، گزارش‌ها، داده‌های نمونه و برخی مسیرهای پذیرش را بررسی می‌کند. تست فقط روی محیط آزمایشی اجرا شود.

## داده‌های نمونه

در دیتابیس خالی، انتظار می‌رود حداقل ۳۰۰ عملیات وزنی، ۹۰ رکورد ساعت کارکرد و ۹۰ رکورد مصرف سوخت ایجاد شود. اجرای مجدد نباید seed را تکرار کند.

## تست‌های تکمیلی لازم

- آزمون UI مرورگر با Chromium و ثبت تصویر صفحات و کنترل‌ها.
- آزمون PWA در قطع و وصل شبکه و بررسی صف درخواست‌ها.
- آزمون دسکتاپ Windows با WebView2 و PostgreSQL محلی.
- آزمون LAN با چند دستگاه واقعی و احراز هویت مجزا.
- آزمون بار و هم‌زمانی، بازیابی پشتیبان و تداوم پس از راه‌اندازی مجدد.
- تطبیق محاسبات و گزارش‌ها با فایل‌های مرجع.

## ثبت نتایج

خطاها و وضعیت اصلاح/تست/پذیرش در `QUALITY/BUG_REGISTER.md` ثبت شوند. اصلاح سورس، تست موفق، انتشار و تأیید مالک محصول چهار وضعیت مستقل‌اند و نباید با هم یکی فرض شوند.
