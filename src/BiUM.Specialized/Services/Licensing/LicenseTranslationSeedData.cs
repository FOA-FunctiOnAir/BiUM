using BiUM.Specialized.Database;
using System;
using System.Collections.Generic;

namespace BiUM.Specialized.Services.Licensing;

internal sealed class LicenseTranslationSeedData : IBiUMTranslationSeedSource
{
    public static IReadOnlyList<BiUMTranslationSeed> Seeds { get; } =
    [
        new(Guid.Parse("01a26503-3c84-7d85-89d0-8814795d658a"), "license_limit_exceeded",
        [
            new(Guid.Parse("01a26503-3c87-7adf-b384-3690c81dac45"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Lisansınızın bu özellik için tanıdığı limit doldu. Devam etmek için planınızı yükseltin veya ek paket alın."),
            new(Guid.Parse("01a26503-3c89-7feb-a4b9-c6de6ad68160"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Your licence limit for this feature has been reached. Upgrade your plan or buy an add-on to continue."),
            new(Guid.Parse("01a26503-3c8c-7ef9-ac92-373f4be79c5c"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "تم الوصول إلى حد الترخيص لهذه الميزة. قم بترقية خطتك أو شراء إضافة للمتابعة."),
            new(Guid.Parse("01a26503-3c8e-72bc-ae29-4935eaa99df8"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Das Lizenzlimit für diese Funktion ist erreicht. Aktualisieren Sie Ihren Plan oder kaufen Sie ein Add-on, um fortzufahren."),
            new(Guid.Parse("01a26503-3c91-7afa-a88d-570fd4a9940f"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Достигнут лимит лицензии для этой функции. Повысьте тариф или купите дополнение, чтобы продолжить."),
            new(Guid.Parse("01a26503-3c94-7009-a3dc-0fb92e292a18"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此功能的许可限额已用完。请升级您的套餐或购买附加包以继续。"),
            new(Guid.Parse("01a26503-3c96-78ce-a465-9ae032bec7a5"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Se alcanzó el límite de licencia para esta función. Mejore su plan o compre un complemento para continuar."),
            new(Guid.Parse("01a26503-3c99-7a58-a5df-5d245ceca2f5"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "La limite de licence pour cette fonctionnalité est atteinte. Passez à un plan supérieur ou achetez une option pour continuer."),
            new(Guid.Parse("01a26503-3c9b-7a6f-95d0-3d5c580829d5"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O limite da licença para este recurso foi atingido. Faça upgrade do plano ou compre um complemento para continuar."),
            new(Guid.Parse("01a26503-3c9e-7258-a172-112ad4c2e40c"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Ushbu imkoniyat uchun litsenziya limiti tugadi. Davom etish uchun tarifingizni oshiring yoki qo'shimcha paket xarid qiling."),
            new(Guid.Parse("01a26503-3ca1-7016-a0b5-7833f8423186"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu xüsusiyyət üçün lisenziya limiti dolub. Davam etmək üçün planınızı yüksəldin və ya əlavə paket alın.")
        ]),
        new(Guid.Parse("01a26503-3ca3-7732-994d-6e4d41c7f311"), "license_feature_required",
        [
            new(Guid.Parse("01a26503-3ca6-73b3-a280-ad0b8abea844"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu özellik lisansınızda yer almıyor. Kullanmak için ilgili paketi etkinleştirin."),
            new(Guid.Parse("01a26503-3ca9-7f78-a502-e29f216dee3a"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This feature is not included in your licence. Activate the related package to use it."),
            new(Guid.Parse("01a26503-3cab-7ccd-8432-4505235789e6"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "هذه الميزة غير مشمولة في ترخيصك. فعّل الحزمة المعنية لاستخدامها."),
            new(Guid.Parse("01a26503-3cae-7e50-9a3d-a441cba198c3"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Diese Funktion ist in Ihrer Lizenz nicht enthalten. Aktivieren Sie das zugehörige Paket, um sie zu nutzen."),
            new(Guid.Parse("01a26503-3cb1-70c9-bfa9-0c54079b5741"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Эта функция не входит в вашу лицензию. Активируйте соответствующий пакет, чтобы использовать её."),
            new(Guid.Parse("01a26503-3cb4-7c98-b6e2-2514eb468c42"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "您的许可不包含此功能。请启用相关套餐后使用。"),
            new(Guid.Parse("01a26503-3cb6-73e8-aec0-1ba84c92d729"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Esta función no está incluida en su licencia. Active el paquete correspondiente para usarla."),
            new(Guid.Parse("01a26503-3cb8-766a-952f-a1c30a3ad88c"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Cette fonctionnalité n'est pas incluse dans votre licence. Activez le pack correspondant pour l'utiliser."),
            new(Guid.Parse("01a26503-3cbb-713b-94b9-f0b15b527df8"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Este recurso não está incluído na sua licença. Ative o pacote correspondente para usá-lo."),
            new(Guid.Parse("01a26503-3cbd-7095-8fb9-f1cf7a129cff"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu imkoniyat litsenziyangizga kirmaydi. Undan foydalanish uchun tegishli paketni faollashtiring."),
            new(Guid.Parse("01a26503-3cc0-7c66-be78-8dbf68efd7cf"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu xüsusiyyət lisenziyanıza daxil deyil. İstifadə etmək üçün müvafiq paketi aktivləşdirin.")
        ]),
        new(Guid.Parse("01a26503-3cc3-7987-88c9-c2a76ae3de46"), "license_read_only",
        [
            new(Guid.Parse("01a26503-3cc5-739a-be2a-3bdaa42d6d79"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Lisansınız ödeme beklediği için salt okunur durumda. Değişiklik yapmak için ödemenizi tamamlayın."),
            new(Guid.Parse("01a26503-3cc7-7a10-bc00-ef5882552e05"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Your licence is read-only because a payment is pending. Complete your payment to make changes."),
            new(Guid.Parse("01a26503-3cca-7ff9-9a88-a4f88f7c4d4f"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "ترخيصك في وضع القراءة فقط بسبب دفعة معلقة. أكمل الدفع لإجراء التغييرات."),
            new(Guid.Parse("01a26503-3ccc-70e2-8c98-31833a8ab980"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Ihre Lizenz ist schreibgeschützt, da eine Zahlung aussteht. Schließen Sie die Zahlung ab, um Änderungen vorzunehmen."),
            new(Guid.Parse("01a26503-3ccf-7b77-a235-bc1c1ffd76b8"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Ваша лицензия доступна только для чтения, так как ожидается оплата. Завершите оплату, чтобы вносить изменения."),
            new(Guid.Parse("01a26503-3cd1-78b6-b202-9c1b48753e9a"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "由于付款待处理，您的许可处于只读状态。请完成付款后再进行更改。"),
            new(Guid.Parse("01a26503-3cd4-7cc7-8e68-79e6d1231847"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Su licencia está en modo de solo lectura porque hay un pago pendiente. Complete el pago para realizar cambios."),
            new(Guid.Parse("01a26503-3cd6-7bef-9889-2f025c98a8c3"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Votre licence est en lecture seule car un paiement est en attente. Finalisez le paiement pour effectuer des modifications."),
            new(Guid.Parse("01a26503-3cd9-7206-b787-0833374d52bc"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Sua licença está somente leitura porque há um pagamento pendente. Conclua o pagamento para fazer alterações."),
            new(Guid.Parse("01a26503-3cdb-7ef5-96a3-ad3d9ab79ee0"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "To'lov kutilayotgani sababli litsenziyangiz faqat o'qish rejimida. O'zgartirish kiritish uchun to'lovni yakunlang."),
            new(Guid.Parse("01a26503-3cde-7ec2-bdf9-211635813784"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Ödəniş gözlənildiyi üçün lisenziyanız yalnız oxuma rejimindədir. Dəyişiklik etmək üçün ödənişi tamamlayın.")
        ]),
        new(Guid.Parse("01a26503-3ce1-7e3b-a4f6-34ff19b97868"), "license_suspended",
        [
            new(Guid.Parse("01a26503-3ce3-78d1-8639-b17a1ab2d119"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Lisansınız ödeme alınamadığı için askıya alındı. Erişimi yeniden açmak için ödemenizi tamamlayın."),
            new(Guid.Parse("01a26503-3ce6-75e8-991f-19bf0e1788ae"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Your licence has been suspended because payment was not received. Complete your payment to restore access."),
            new(Guid.Parse("01a26503-3ce8-7fe2-9a65-e0cfcbaf523a"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "تم تعليق ترخيصك لعدم استلام الدفعة. أكمل الدفع لاستعادة الوصول."),
            new(Guid.Parse("01a26503-3ceb-74f1-b1e9-3aa2b81f906b"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Ihre Lizenz wurde gesperrt, da keine Zahlung eingegangen ist. Schließen Sie die Zahlung ab, um den Zugang wiederherzustellen."),
            new(Guid.Parse("01a26503-3ced-7ffb-8371-3c03bea3a712"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Ваша лицензия приостановлена, так как оплата не поступила. Завершите оплату, чтобы восстановить доступ."),
            new(Guid.Parse("01a26503-3cf0-7fba-a1d8-ca99f833f7e4"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "由于未收到付款，您的许可已被暂停。请完成付款以恢复访问。"),
            new(Guid.Parse("01a26503-3cf2-7ac1-8d65-7fb0c0b72720"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Su licencia ha sido suspendida porque no se recibió el pago. Complete el pago para restablecer el acceso."),
            new(Guid.Parse("01a26503-3cf5-795b-b14c-32de4f7f98bf"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Votre licence a été suspendue faute de paiement. Finalisez le paiement pour rétablir l'accès."),
            new(Guid.Parse("01a26503-3cf7-73b2-894b-ab8031b235a4"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Sua licença foi suspensa porque o pagamento não foi recebido. Conclua o pagamento para restaurar o acesso."),
            new(Guid.Parse("01a26503-3cfa-7c75-88db-cc58a440628c"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "To'lov olinmagani sababli litsenziyangiz to'xtatildi. Kirishni tiklash uchun to'lovni yakunlang."),
            new(Guid.Parse("01a26503-3cfc-7fe6-8210-8fab2870fabf"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Ödəniş alınmadığı üçün lisenziyanız dayandırılıb. Girişi bərpa etmək üçün ödənişi tamamlayın.")
        ]),
        new(Guid.Parse("01a26503-3cff-75ad-837d-b8ba59412004"), "license_passive",
        [
            new(Guid.Parse("01a26503-3d01-75e6-9f59-507003cc098e"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Lisansınız pasif durumda. Verileriniz korunuyor; yeniden etkinleştirmek için Planım ekranından ödeme yapın."),
            new(Guid.Parse("01a26503-3d04-7fa3-a674-719379fde856"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Your licence is passive. Your data is kept; pay from the My Plan screen to reactivate it."),
            new(Guid.Parse("01a26503-3d07-7568-8140-2fc0ce399b5e"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "ترخيصك غير نشط. بياناتك محفوظة؛ ادفع من شاشة خطتي لإعادة تفعيله."),
            new(Guid.Parse("01a26503-3d09-744d-89c2-286a9afc589c"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Ihre Lizenz ist passiv. Ihre Daten bleiben erhalten; zahlen Sie im Bereich „Mein Plan“, um sie zu reaktivieren."),
            new(Guid.Parse("01a26503-3d0c-7f05-85c3-37e755a2c3e5"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Ваша лицензия неактивна. Данные сохранены; оплатите на экране «Мой план», чтобы снова активировать её."),
            new(Guid.Parse("01a26503-3d0e-78e5-93e1-d42933c874c0"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "您的许可处于停用状态。您的数据已保留；请在“我的套餐”页面付款以重新激活。"),
            new(Guid.Parse("01a26503-3d11-7e49-8e9b-d96f973073dd"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Su licencia está pasiva. Sus datos se conservan; pague desde la pantalla Mi plan para reactivarla."),
            new(Guid.Parse("01a26503-3d13-75d1-abbf-7adbcdfb3524"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Votre licence est inactive. Vos données sont conservées ; payez depuis l'écran Mon plan pour la réactiver."),
            new(Guid.Parse("01a26503-3d16-7387-bc7e-4bbbb79f655f"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Sua licença está passiva. Seus dados são mantidos; pague na tela Meu plano para reativá-la."),
            new(Guid.Parse("01a26503-3d18-7c0c-a9af-b3c5e8ac3ab8"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Litsenziyangiz nofaol. Ma'lumotlaringiz saqlanadi; qayta faollashtirish uchun Mening tarifim ekranidan to'lov qiling."),
            new(Guid.Parse("01a26503-3d1b-7192-b6fe-d7addd899338"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Lisenziyanız passivdir. Məlumatlarınız qorunur; yenidən aktivləşdirmək üçün Planım ekranından ödəniş edin.")
        ]),
        new(Guid.Parse("01a26503-3d1d-7568-a6b8-4150162134ff"), "license_usage_access_denied",
        [
            new(Guid.Parse("01a26503-3d20-7106-9d72-2190aa9fb59f"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Lisans kullanım bilgisi yalnızca lisans sahibi, System tenant'ı veya uygulama istemcisi tarafından okunabilir."),
            new(Guid.Parse("01a26503-3d22-7635-84b4-879bcff85f69"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Licence usage can only be read by the licence holder, the System tenant or an application client."),
            new(Guid.Parse("01a26503-3d25-7cab-b5aa-336f926275e8"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن قراءة استخدام الترخيص إلا من قبل صاحب الترخيص أو مستأجر System أو عميل التطبيق."),
            new(Guid.Parse("01a26503-3d27-7f98-a506-221f424a4079"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Die Lizenznutzung kann nur vom Lizenzinhaber, dem System-Mandanten oder einem Anwendungsclient gelesen werden."),
            new(Guid.Parse("01a26503-3d2a-74f8-82f9-d9fa966b91ec"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Использование лицензии могут просматривать только владелец лицензии, арендатор System или клиент приложения."),
            new(Guid.Parse("01a26503-3d2d-7dc6-b1b9-17f9f5a3231e"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "只有许可持有人、System 租户或应用客户端可以读取许可使用情况。"),
            new(Guid.Parse("01a26503-3d2f-7b9c-ba6e-cf428bf8f2b2"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "El uso de la licencia solo puede ser consultado por el titular de la licencia, el inquilino System o un cliente de aplicación."),
            new(Guid.Parse("01a26503-3d32-7596-a474-9e3fdd488d27"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "L'utilisation de la licence ne peut être consultée que par le titulaire, le locataire System ou un client applicatif."),
            new(Guid.Parse("01a26503-3d34-7e6c-8c7c-5b194e3930f6"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O uso da licença só pode ser lido pelo titular da licença, pelo tenant System ou por um cliente de aplicação."),
            new(Guid.Parse("01a26503-3d37-7aa2-9918-7ac49d4a5626"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Litsenziyadan foydalanishni faqat litsenziya egasi, System tenanti yoki ilova mijozi o'qiy oladi."),
            new(Guid.Parse("01a26503-3d39-78aa-be0e-d44eca81c928"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Lisenziya istifadəsini yalnız lisenziya sahibi, System tenantı və ya tətbiq müştərisi oxuya bilər.")
        ]),
        new(Guid.Parse("01a28f9b-8aa1-770f-9408-f86f7c9200fc"), "license_user_quota_exceeded",
        [
            new(Guid.Parse("01a28f9b-8aa4-740c-8a5f-2e3f0e6c1596"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Firmanızın bu uygulamada size tanıdığı aylık kullanım hakkı doldu. Ek hak için firma yöneticinize başvurun."),
            new(Guid.Parse("01a28f9b-8aa6-717c-a3a9-2a2a9b2f764f"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "The monthly allowance your organisation has given you in this application has been used up. Ask your organisation administrator for more."),
            new(Guid.Parse("01a28f9b-8aa9-7b7d-8906-eb488bd21faa"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "تم استنفاد الحصة الشهرية التي منحتها لك مؤسستك في هذا التطبيق. اطلب المزيد من مسؤول مؤسستك."),
            new(Guid.Parse("01a28f9b-8aab-7582-8c8b-5210b8244072"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Das monatliche Kontingent, das Ihre Organisation Ihnen in dieser Anwendung gewährt, ist aufgebraucht. Wenden Sie sich für mehr an Ihren Administrator."),
            new(Guid.Parse("01a28f9b-8aae-741c-89f4-73211373e50d"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Месячный лимит, выделенный вам организацией в этом приложении, исчерпан. Обратитесь к администратору организации."),
            new(Guid.Parse("01a28f9b-8ab0-7037-8ec8-cc651815369c"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "您的组织在此应用中为您分配的每月额度已用完。请联系组织管理员获取更多额度。"),
            new(Guid.Parse("01a28f9b-8ab3-7e74-b0c0-0f78b469480a"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Se agotó la cuota mensual que su organización le asignó en esta aplicación. Solicite más a su administrador."),
            new(Guid.Parse("01a28f9b-8ab5-76af-bf1b-ac135da51876"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Le quota mensuel attribué par votre organisation dans cette application est épuisé. Demandez-en davantage à votre administrateur."),
            new(Guid.Parse("01a28f9b-8ab8-75eb-8bc0-e23df0f5ecfb"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "A cota mensal que sua organização lhe concedeu neste aplicativo foi esgotada. Solicite mais ao administrador da organização."),
            new(Guid.Parse("01a28f9b-8aba-7b0c-bd3c-61424273582e"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Tashkilotingiz ushbu ilovada sizga ajratgan oylik limit tugadi. Qo'shimcha limit uchun tashkilot administratoriga murojaat qiling."),
            new(Guid.Parse("01a28f9b-8abd-7100-8924-0505c53f328c"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Təşkilatınızın bu tətbiqdə sizə ayırdığı aylıq limit bitdi. Əlavə limit üçün təşkilat administratoruna müraciət edin.")
        ])
    ];

    public IReadOnlyList<BiUMTranslationSeed> Translations => Seeds;
}