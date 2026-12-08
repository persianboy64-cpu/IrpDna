# وضعیت انتقال سورس IRP

## منتقل‌شده در این شاخه

| فایل | توضیح |
|---|---|
| `VBA/Engines/modDailyWeightEngine_Normalized.bas` | موتور تجمیع وزن، خدمات و ساعات مبتنی بر DM3 |
| `VBA/Functions/modFormulaFunctions_Normalized.bas` | توابع worksheet از جمله `irpRate` و UDFهای مرتبط |
| `VBA/DataModel/modDMConnection.bas` | کد اتصال و اجرای DAX بازیابی‌شده از خروجی متنی |
| `VBA/DateEngine/IRP_PersianDate_ENGINE_FINAL_3_TEXTENGINE.bas` | موتور تاریخ شمسی نسخه FINAL 3 STABLE همراه Text Engine |
| `VBA/Utilities/modIRPTextUtils.bas` | نرمال‌سازی متن فارسی/عربی |
| `VBA/Functions/mdIrpFunctions_Updated.bas` | توابع تشخیص دستگاه و ابزارهای مرتبط |
| `Documentation/IRP_VBA_Performance_Audit_Full.txt` | گزارش ممیزی و برنامهٔ بهینه‌سازی |
| `Tests/ValidationFormulas.txt` | فرمول‌های نمونه برای تست |

## فایل‌های موردنیاز برای تکمیل انتقال

گزارش ممیزی، این فایل‌ها را نیز در مجموعهٔ مبنا ثبت کرده است؛ اما متن کامل و قابل‌انتقال همهٔ آن‌ها در خروجی‌های قابل‌خواندن فعلی در دسترس نبود:

- `modDMDataReader(1).bas`
- `modDMCache(1).bas`
- `clsDMCacheItem.cls`
- `modDMError_Enhanced(2).bas`
- `modBaseError.bas`
- `modPerformance.bas`
- نسخهٔ جاری `modIrpDate.bas` در صورت تفاوت با موتور تاریخ منتقل‌شده
- سورس‌های مستقل Power Query، به‌ویژه `qFactFinal_PriorityRate_FixPella.m` و Queryهای وابسته

## وضعیت صحت‌سنجی

- انتقال فایل‌ها به این شاخه: انجام‌شده برای فایل‌های فهرست‌شده در بالا.
- Compile در VBE: انجام نشده.
- تست اجرای UDFها در Excel: انجام نشده.
- تست اتصال Data Model و Cache: انجام نشده.
- اجرای Power Query در Excel: انجام نشده.
- تست رگرسیون اعداد مالی و عملکرد: انجام نشده.

**این شاخه یک snapshot اولیهٔ سورس است، نه نسخهٔ قابل‌انتشار یا جایگزین Workbook عملیاتی.** تا زمان انتقال فایل‌های وابسته و اجرای تست‌های Excel، از ادعای کامل‌بودن یا Compile موفق خودداری می‌شود.
