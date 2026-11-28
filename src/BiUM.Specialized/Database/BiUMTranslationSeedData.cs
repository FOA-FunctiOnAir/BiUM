using System;
using System.Collections.Generic;

namespace BiUM.Specialized.Database;

internal static class BiUMTranslationSeedData
{
    public static IReadOnlyList<BiUMTranslationSeed> Translations { get; } =
    [
        new(Guid.Parse("01a21c9f-85ed-74eb-aa9b-73d7aaf176e9"), "bolt_system_application_required",
        [
            new(Guid.Parse("01a21c9f-85ed-7b2d-b727-fa36d8980ee7"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bolt işlemleri yalnızca BiDynamic uygulamasında System tenant'ı ile yapılabilir."),
            new(Guid.Parse("01a21c9f-85ed-7605-94f4-8a6e357b06b9"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Bolt operations can only be performed in the BiDynamic application with the System tenant."),
            new(Guid.Parse("01a21c9f-85ed-7ecd-a0c1-8f17fb6ce90d"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن تنفيذ عمليات Bolt إلا في تطبيق BiDynamic باستخدام مستأجر System."),
            new(Guid.Parse("01a21c9f-85ed-7604-ab65-492e6a9eedc1"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Bolt-Vorgänge können nur in der BiDynamic-Anwendung mit dem System-Mandanten ausgeführt werden."),
            new(Guid.Parse("01a21c9f-85ed-76e2-94c8-339c26426f51"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Операции Bolt можно выполнять только в приложении BiDynamic с арендатором System."),
            new(Guid.Parse("01a21c9f-85ed-7d23-b445-3e62cde961ce"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "Bolt 操作只能在 BiDynamic 应用中使用 System 租户执行。"),
            new(Guid.Parse("01a21c9f-85ed-735a-b69e-2a8a01bb5ff5"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Las operaciones de Bolt solo se pueden realizar en la aplicación BiDynamic con el inquilino System."),
            new(Guid.Parse("01a21c9f-85ed-71f6-9652-10f970c2c97b"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Les opérations Bolt ne peuvent être effectuées que dans l'application BiDynamic avec le locataire System."),
            new(Guid.Parse("01a21c9f-85ed-7db1-8115-7b3fe2036fde"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "As operações do Bolt só podem ser realizadas no aplicativo BiDynamic com o tenant System."),
            new(Guid.Parse("01a21c9f-85ed-7289-9e36-df49e5ca13fd"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bolt amallarini faqat BiDynamic ilovasida System tenanti bilan bajarish mumkin."),
            new(Guid.Parse("01a21c9f-85ed-753f-91d3-e42cf135d14a"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bolt əməliyyatları yalnız BiDynamic tətbiqində System tenantı ilə icra edilə bilər.")
        ]),
        new(Guid.Parse("01a21c9f-85ed-7bf9-afb2-787f4a3c856d"), "bolt_system_record_required",
        [
            new(Guid.Parse("01a21c9f-85ed-7127-b4f5-7643515bf8b5"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bolt'a yalnızca System tenant'ına ait kayıtlar gönderilebilir."),
            new(Guid.Parse("01a21c9f-85ed-7f53-867b-9dcb2bb53c7e"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Only System tenant records can be sent to Bolt."),
            new(Guid.Parse("01a21c9f-85ed-7553-98c5-773cc0b099f0"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "يمكن إرسال سجلات مستأجر System فقط إلى Bolt."),
            new(Guid.Parse("01a21c9f-85ed-7e36-9b75-be99c9babd78"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Nur Datensätze des System-Mandanten können an Bolt gesendet werden."),
            new(Guid.Parse("01a21c9f-85ed-7326-8e54-01dbd63e89b3"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "В Bolt можно отправлять только записи арендатора System."),
            new(Guid.Parse("01a21c9f-85ed-72c3-8e12-2cc92a861f02"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "只能将 System 租户的记录发送到 Bolt。"),
            new(Guid.Parse("01a21c9f-85ed-7cb0-99e1-f5d0bab24015"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Solo se pueden enviar a Bolt registros del inquilino System."),
            new(Guid.Parse("01a21c9f-85ed-77e0-990a-54c4dc0bb756"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Seuls les enregistrements du locataire System peuvent être envoyés à Bolt."),
            new(Guid.Parse("01a21c9f-85ed-766c-a205-aeee2d6eaba2"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Somente registros do tenant System podem ser enviados ao Bolt."),
            new(Guid.Parse("01a21c9f-85ed-7f91-84ef-e5d42d8f3240"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Boltga faqat System tenantiga tegishli yozuvlarni yuborish mumkin."),
            new(Guid.Parse("01a21c9f-85ed-7c84-80af-53bbadfb56fb"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bolt-a yalnız System tenantına aid qeydlər göndərilə bilər.")
        ]),
        new(Guid.Parse("01a21c9f-85ed-7dab-a260-7dc65228bdbc"), "bolt_write_not_allowed",
        [
            new(Guid.Parse("01a21c9f-85ed-756d-9a55-42f64810d648"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu ortamdan Bolt'a gönderim yapılamaz; Bolt yalnızca geliştirme ortamından beslenir."),
            new(Guid.Parse("01a21c9f-85ed-7c4a-b0c4-002023cf2fc7"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Sending to Bolt is not allowed from this environment; Bolt is fed only from development."),
            new(Guid.Parse("01a21c9f-85ed-7132-a78d-0728feaf62c5"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يُسمح بالإرسال إلى Bolt من هذه البيئة؛ تتم تغذية Bolt من بيئة التطوير فقط."),
            new(Guid.Parse("01a21c9f-85ed-7c9a-8412-9485c207d6a9"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Das Senden an Bolt ist aus dieser Umgebung nicht erlaubt; Bolt wird nur aus der Entwicklung befüllt."),
            new(Guid.Parse("01a21c9f-85ed-7765-99b2-9dec217358d2"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Отправка в Bolt из этой среды запрещена; Bolt наполняется только из среды разработки."),
            new(Guid.Parse("01a21c9f-85ed-7907-84a8-b284df421a73"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此环境不允许发送到 Bolt；Bolt 仅由开发环境提供数据。"),
            new(Guid.Parse("01a21c9f-85ed-7789-bd49-c67c9213b6c4"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "No se permite enviar a Bolt desde este entorno; Bolt solo se alimenta desde desarrollo."),
            new(Guid.Parse("01a21c9f-85ed-7411-af64-8d55b3070ae0"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "L'envoi vers Bolt n'est pas autorisé depuis cet environnement ; Bolt est alimenté uniquement depuis le développement."),
            new(Guid.Parse("01a21c9f-85ed-7abe-abfc-259c9a376c09"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O envio para o Bolt não é permitido a partir deste ambiente; o Bolt é alimentado apenas pelo desenvolvimento."),
            new(Guid.Parse("01a21c9f-85ed-7084-a76f-e4a0715d9015"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu muhitdan Boltga yuborish mumkin emas; Bolt faqat ishlab chiqish muhitidan to'ldiriladi."),
            new(Guid.Parse("01a21c9f-85ed-76a0-a929-996e2b6388c1"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu mühitdən Bolt-a göndərmək olmaz; Bolt yalnız inkişaf mühitindən qidalanır.")
        ]),
        new(Guid.Parse("01a21c9f-85ed-71bc-9851-dc85279dd040"), "bolt_push_job_not_found",
        [
            new(Guid.Parse("01a21c9f-85ed-7018-8d80-fe3b88dcfd4a"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bolt gönderim işi bulunamadı."),
            new(Guid.Parse("01a21c9f-85ed-7f26-b7cf-7a579f0b64d9"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Bolt push job not found."),
            new(Guid.Parse("01a21c9f-85ed-732f-bc05-5b93399e35e9"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لم يتم العثور على مهمة إرسال Bolt."),
            new(Guid.Parse("01a21c9f-85ed-763e-974b-495a7cc5b5b4"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Bolt-Sendeauftrag wurde nicht gefunden."),
            new(Guid.Parse("01a21c9f-85ed-75c4-9f63-9ae5b7a3f7ae"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Задание отправки в Bolt не найдено."),
            new(Guid.Parse("01a21c9f-85ed-7dc3-b7a7-d0774c98fbd0"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "未找到 Bolt 发送任务。"),
            new(Guid.Parse("01a21c9f-85ed-713a-862c-f16b2645a82d"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "No se encontró el trabajo de envío a Bolt."),
            new(Guid.Parse("01a21c9f-85ed-7bef-9884-408678fe9e76"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Tâche d'envoi Bolt introuvable."),
            new(Guid.Parse("01a21c9f-85ed-7848-a204-43a7e5b15871"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Tarefa de envio ao Bolt não encontrada."),
            new(Guid.Parse("01a21c9f-85ed-7cbe-8c8a-0f238e75d640"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bolt yuborish vazifasi topilmadi."),
            new(Guid.Parse("01a21c9f-85ed-7a78-b7f7-e610a8a300eb"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bolt göndərmə tapşırığı tapılmadı.")
        ]),
        new(Guid.Parse("01a21c9f-85ed-7c07-a0e0-b927727a88a9"), "bolt_push_already_running",
        [
            new(Guid.Parse("01a21c9f-85ed-7fc2-8fc2-c9b1d7e880e6"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Başka bir Bolt gönderimi şu anda çalışıyor. Bitince tekrar deneyin."),
            new(Guid.Parse("01a21c9f-85ed-7857-9ae5-097706b360f5"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Another Bolt push is currently running. Try again when it finishes."),
            new(Guid.Parse("01a21c9f-85ed-7225-967d-7cd0397b4a61"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "هناك عملية إرسال Bolt أخرى قيد التشغيل حاليًا. حاول مرة أخرى عند انتهائها."),
            new(Guid.Parse("01a21c9f-85ed-70ab-93ea-9f88a9a33eb2"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Ein anderer Bolt-Sendevorgang läuft gerade. Versuchen Sie es erneut, wenn er abgeschlossen ist."),
            new(Guid.Parse("01a21c9f-85ed-71e6-9baa-888591132a5b"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Сейчас выполняется другая отправка в Bolt. Повторите попытку после её завершения."),
            new(Guid.Parse("01a21c9f-85ed-789f-ba39-8c57cf9cec74"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "另一个 Bolt 发送任务正在运行。请在其完成后重试。"),
            new(Guid.Parse("01a21c9f-85ed-76a0-9efe-c3e72d696882"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Otro envío a Bolt está en curso. Inténtelo de nuevo cuando termine."),
            new(Guid.Parse("01a21c9f-85ed-7a94-96ca-3aaa4e03314a"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Un autre envoi Bolt est en cours. Réessayez lorsqu'il sera terminé."),
            new(Guid.Parse("01a21c9f-85ed-7877-a7ae-600f9f7c9bcd"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Outro envio ao Bolt está em andamento. Tente novamente quando terminar."),
            new(Guid.Parse("01a21c9f-85ed-7f1c-aed5-b6317379b4c8"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Boshqa Bolt yuborish jarayoni hozir ishlamoqda. U tugagach qayta urinib ko'ring."),
            new(Guid.Parse("01a21c9f-85ed-7cd6-b6d5-7952b1958b19"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Başqa bir Bolt göndərməsi hazırda icra olunur. Bitdikdən sonra yenidən cəhd edin.")
        ]),
        new(Guid.Parse("01a21d9d-0b93-7610-8d77-85e12e2aa8c6"), "bolt_service_authentication_not_supported",
        [
            new(Guid.Parse("01a21d9d-0b93-7eb8-b243-88929a32d455"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Kimlik doğrulama tanımı bağlı servisler Bolt'a gönderilemez; kimlik bilgileri her ortamda ayrı tanımlanır."),
            new(Guid.Parse("01a21d9d-0b93-7875-bbf3-06ce649ad5b3"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Services with an authentication definition cannot be sent to Bolt; credentials are defined separately in each environment."),
            new(Guid.Parse("01a21d9d-0b93-7cd9-8843-9989b499917b"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن إرسال الخدمات المرتبطة بتعريف مصادقة إلى Bolt؛ يتم تعريف بيانات الاعتماد بشكل منفصل في كل بيئة."),
            new(Guid.Parse("01a21d9d-0b93-746b-bc51-8d547d18244c"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Dienste mit einer Authentifizierungsdefinition können nicht an Bolt gesendet werden; Anmeldedaten werden in jeder Umgebung separat definiert."),
            new(Guid.Parse("01a21d9d-0b93-7a46-aaea-40bd8cf8193e"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Сервисы с определением аутентификации нельзя отправить в Bolt; учетные данные задаются отдельно в каждой среде."),
            new(Guid.Parse("01a21d9d-0b93-7d26-97db-149bb6d22dc2"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "关联身份验证定义的服务无法发送到 Bolt；凭据在每个环境中单独定义。"),
            new(Guid.Parse("01a21d9d-0b93-77cb-8418-f9a69441043b"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Los servicios con una definición de autenticación no se pueden enviar a Bolt; las credenciales se definen por separado en cada entorno."),
            new(Guid.Parse("01a21d9d-0b93-749c-a64f-23d9dba16bc4"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Les services liés à une définition d'authentification ne peuvent pas être envoyés à Bolt ; les identifiants sont définis séparément dans chaque environnement."),
            new(Guid.Parse("01a21d9d-0b93-76ab-b252-667b2d0aebe5"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Serviços com definição de autenticação não podem ser enviados ao Bolt; as credenciais são definidas separadamente em cada ambiente."),
            new(Guid.Parse("01a21d9d-0b93-7d77-b879-d685f1fdcc08"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Autentifikatsiya taʼrifi bog'langan servislarni Boltga yuborib bo'lmaydi; kirish maʼlumotlari har bir muhitda alohida belgilanadi."),
            new(Guid.Parse("01a21d9d-0b93-7249-ab28-cc0c3524e2c0"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Autentifikasiya təsviri bağlı servislər Bolt-a göndərilə bilməz; giriş məlumatları hər mühitdə ayrıca təyin edilir.")
        ]),
        new(Guid.Parse("01a21d9d-0b93-79e4-b403-f7188aa6f442"), "bolt_event_credential_not_supported",
        [
            new(Guid.Parse("01a21d9d-0b93-717a-8240-d15c1b017887"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Kimlik bilgisi bağlı event'ler Bolt'a gönderilemez; kimlik bilgileri her ortamda ayrı tanımlanır."),
            new(Guid.Parse("01a21d9d-0b93-7c0d-a9a5-7b0f884c688f"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Events with a credential cannot be sent to Bolt; credentials are defined separately in each environment."),
            new(Guid.Parse("01a21d9d-0b93-78a2-a4a8-d1e1f54bb94d"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن إرسال الأحداث المرتبطة ببيانات اعتماد إلى Bolt؛ يتم تعريف بيانات الاعتماد بشكل منفصل في كل بيئة."),
            new(Guid.Parse("01a21d9d-0b93-7362-a245-13437e530797"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Ereignisse mit Anmeldedaten können nicht an Bolt gesendet werden; Anmeldedaten werden in jeder Umgebung separat definiert."),
            new(Guid.Parse("01a21d9d-0b93-7999-9749-b294645976b8"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "События с учетными данными нельзя отправить в Bolt; учетные данные задаются отдельно в каждой среде."),
            new(Guid.Parse("01a21d9d-0b93-70f9-99b9-b18336fa7c6e"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "关联凭据的事件无法发送到 Bolt；凭据在每个环境中单独定义。"),
            new(Guid.Parse("01a21d9d-0b93-7348-96d2-9eff082d0c2a"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Los eventos con credenciales no se pueden enviar a Bolt; las credenciales se definen por separado en cada entorno."),
            new(Guid.Parse("01a21d9d-0b93-7083-84d3-ee445222a642"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Les événements liés à des identifiants ne peuvent pas être envoyés à Bolt ; les identifiants sont définis séparément dans chaque environnement."),
            new(Guid.Parse("01a21d9d-0b93-7bee-b990-a7a3b3384928"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Eventos com credenciais não podem ser enviados ao Bolt; as credenciais são definidas separadamente em cada ambiente."),
            new(Guid.Parse("01a21d9d-0b93-75ae-ad7f-0d28987d2b82"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Kirish maʼlumoti bog'langan eventlarni Boltga yuborib bo'lmaydi; kirish maʼlumotlari har bir muhitda alohida belgilanadi."),
            new(Guid.Parse("01a21d9d-0b93-78af-918b-8cba161aa533"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Giriş məlumatı bağlı event-lər Bolt-a göndərilə bilməz; giriş məlumatları hər mühitdə ayrıca təyin edilir.")
        ])
    ];
}

internal sealed record BiUMTranslationSeed(Guid Id, string Code, IReadOnlyList<BiUMTranslationDetailSeed> Details);

internal sealed record BiUMTranslationDetailSeed(Guid Id, Guid LanguageId, string Text);