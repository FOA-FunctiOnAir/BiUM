using BiUM.Specialized.Database;
using System;
using System.Collections.Generic;

namespace BiUM.Bolt.Database;

internal sealed class BoltTranslationSeedData : IBiUMTranslationSeedSource
{
    public static IReadOnlyList<BiUMTranslationSeed> Seeds { get; } =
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
        new(Guid.Parse("01a25604-9bd3-72d2-b05f-66494594ac91"), "bolt_read_not_allowed",
        [
            new(Guid.Parse("01a25604-9bc8-726e-a3c1-af7f7d67d458"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu ortam Bolt'tan okumaz; Bolt'tan güncelleme yalnızca geliştirme dışındaki ortamlarda yapılabilir."),
            new(Guid.Parse("01a25604-9bc9-79bb-a35a-7d3a09526666"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This environment does not read from Bolt; updating from Bolt is only possible outside the development environment."),
            new(Guid.Parse("01a25604-9bca-76b9-bae8-73409d7481fe"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "هذه البيئة لا تقرأ من Bolt؛ لا يمكن التحديث من Bolt إلا خارج بيئة التطوير."),
            new(Guid.Parse("01a25604-9bcb-76fd-853f-b2d281daee6e"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Diese Umgebung liest nicht aus Bolt; die Aktualisierung aus Bolt ist nur außerhalb der Entwicklungsumgebung möglich."),
            new(Guid.Parse("01a25604-9bcc-738e-86e5-ca8ba2a10132"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Эта среда не читает из Bolt; обновление из Bolt возможно только вне среды разработки."),
            new(Guid.Parse("01a25604-9bcd-7adc-8400-9aee7d12b0ff"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此环境不从 Bolt 读取；只能在开发环境以外的环境中从 Bolt 更新。"),
            new(Guid.Parse("01a25604-9bce-7975-8f0d-646735914ade"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Este entorno no lee de Bolt; la actualización desde Bolt solo es posible fuera del entorno de desarrollo."),
            new(Guid.Parse("01a25604-9bcf-7f30-bf92-3d9d61d848b2"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Cet environnement ne lit pas depuis Bolt ; la mise à jour depuis Bolt n'est possible qu'en dehors de l'environnement de développement."),
            new(Guid.Parse("01a25604-9bd0-76d7-aa45-f7eb695fa968"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Este ambiente não lê do Bolt; a atualização a partir do Bolt só é possível fora do ambiente de desenvolvimento."),
            new(Guid.Parse("01a25604-9bd1-7461-9845-3a4bb4b24cb1"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu muhit Boltdan o'qimaydi; Boltdan yangilash faqat ishlab chiqish muhitidan tashqarida mumkin."),
            new(Guid.Parse("01a25604-9bd2-752e-a469-7bbab7dc5c0c"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu mühit Bolt-dan oxumur; Bolt-dan yeniləmə yalnız inkişaf mühitindən kənarda mümkündür.")
        ]),
        new(Guid.Parse("01a25604-9bdf-724b-90a6-fc49b3e0fc1d"), "bolt_equalize_already_running",
        [
            new(Guid.Parse("01a25604-9bd4-732f-b9d2-86ed4836e569"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu mikroservis için Bolt'tan güncelleme zaten çalışıyor."),
            new(Guid.Parse("01a25604-9bd5-7642-999d-80dfed148220"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "An update from Bolt is already running for this microservice."),
            new(Guid.Parse("01a25604-9bd6-7778-a131-5e29297d4f55"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "يجري بالفعل تحديث من Bolt لهذه الخدمة المصغرة."),
            new(Guid.Parse("01a25604-9bd7-719e-8667-9e8676ff7bf0"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Für diesen Microservice läuft bereits eine Aktualisierung aus Bolt."),
            new(Guid.Parse("01a25604-9bd8-7d69-8667-2f60db99b543"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Обновление из Bolt для этого микросервиса уже выполняется."),
            new(Guid.Parse("01a25604-9bd9-7725-aa58-82d5515a5648"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此微服务的 Bolt 更新已在运行。"),
            new(Guid.Parse("01a25604-9bda-7c37-9f46-7fda37c63d4b"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Ya se está ejecutando una actualización desde Bolt para este microservicio."),
            new(Guid.Parse("01a25604-9bdb-7f06-9ff1-e3717900edba"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Une mise à jour depuis Bolt est déjà en cours pour ce microservice."),
            new(Guid.Parse("01a25604-9bdc-7e95-a7c5-4dbf8ef3346d"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Uma atualização a partir do Bolt já está em execução para este microsserviço."),
            new(Guid.Parse("01a25604-9bdd-7721-8050-cdb2725d5279"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Ushbu mikroservis uchun Boltdan yangilash allaqachon ishlamoqda."),
            new(Guid.Parse("01a25604-9bde-72fe-a902-0a9564ac1e1d"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu mikroxidmət üçün Bolt-dan yeniləmə artıq işləyir.")
        ]),
        new(Guid.Parse("01a25604-9beb-7519-afe3-cb6876c6b36f"), "bolt_compare_already_running",
        [
            new(Guid.Parse("01a25604-9be0-7c18-b24e-7a422df4e94b"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu mikroservis için Bolt karşılaştırması zaten çalışıyor; bitmesini bekleyin."),
            new(Guid.Parse("01a25604-9be1-758d-97ac-6b3670f37bf3"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "A Bolt compare is already running for this microservice; wait for it to finish."),
            new(Guid.Parse("01a25604-9be2-7115-b11c-1c33c36d70b7"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "تجري مقارنة Bolt بالفعل لهذه الخدمة المصغرة؛ انتظر حتى تنتهي."),
            new(Guid.Parse("01a25604-9be3-724e-8610-2a9c1543cdcd"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Für diesen Microservice läuft bereits ein Bolt-Vergleich; warten Sie, bis er abgeschlossen ist."),
            new(Guid.Parse("01a25604-9be4-79a7-b6ad-fb3ea2fef5cc"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Сравнение с Bolt для этого микросервиса уже выполняется; дождитесь завершения."),
            new(Guid.Parse("01a25604-9be5-72dd-ab07-1d931389ec52"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此微服务的 Bolt 比较已在运行，请等待其完成。"),
            new(Guid.Parse("01a25604-9be6-7526-b3d9-a7dc9fe8b7a0"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Ya se está ejecutando una comparación con Bolt para este microservicio; espere a que termine."),
            new(Guid.Parse("01a25604-9be7-7f5d-b811-4dbf966c1497"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Une comparaison Bolt est déjà en cours pour ce microservice ; attendez qu'elle se termine."),
            new(Guid.Parse("01a25604-9be8-7bd2-994a-b03e48529b29"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Uma comparação com o Bolt já está em execução para este microsserviço; aguarde a conclusão."),
            new(Guid.Parse("01a25604-9be9-7e35-bb3d-1186a19fe962"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Ushbu mikroservis uchun Bolt taqqoslashi allaqachon ishlamoqda; tugashini kuting."),
            new(Guid.Parse("01a25604-9bea-746d-8997-824f49ec7ecd"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu mikroxidmət üçün Bolt müqayisəsi artıq işləyir; bitməsini gözləyin.")
        ]),
        new(Guid.Parse("01a25604-9bf7-76a6-b1f1-dedfaf06a0c1"), "bolt_compare_item_not_found",
        [
            new(Guid.Parse("01a25604-9bec-752b-a3b0-d78fc5c60265"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Karşılaştırma sonucu bulunamadı; karşılaştırmayı yeniden çalıştırın."),
            new(Guid.Parse("01a25604-9bed-7ed0-8e34-18c928b980f9"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "The compare result was not found; run the compare again."),
            new(Guid.Parse("01a25604-9bee-77fe-bd33-1fae8e946004"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لم يتم العثور على نتيجة المقارنة؛ أعد تشغيل المقارنة."),
            new(Guid.Parse("01a25604-9bef-7dee-8ae0-f25065555345"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Das Vergleichsergebnis wurde nicht gefunden; führen Sie den Vergleich erneut aus."),
            new(Guid.Parse("01a25604-9bf0-756f-9711-69af0662228a"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Результат сравнения не найден; запустите сравнение снова."),
            new(Guid.Parse("01a25604-9bf1-7850-aae1-9ccaea2bbc34"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "未找到比较结果，请重新运行比较。"),
            new(Guid.Parse("01a25604-9bf2-7250-a5c4-b8316c316432"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "No se encontró el resultado de la comparación; vuelva a ejecutar la comparación."),
            new(Guid.Parse("01a25604-9bf3-7bbc-b0e6-f53704dff853"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Le résultat de la comparaison est introuvable ; relancez la comparaison."),
            new(Guid.Parse("01a25604-9bf4-7b40-93b2-36cf114106c3"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O resultado da comparação não foi encontrado; execute a comparação novamente."),
            new(Guid.Parse("01a25604-9bf5-74c4-8711-7a2b6a60aae4"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Taqqoslash natijasi topilmadi; taqqoslashni qayta ishga tushiring."),
            new(Guid.Parse("01a25604-9bf6-7efd-a07e-4bf06425cec0"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Müqayisə nəticəsi tapılmadı; müqayisəni yenidən işə salın.")
        ]),
        new(Guid.Parse("01a25604-9c03-7d3e-b7bd-84ada0a105b8"), "bolt_compare_item_bolt_only",
        [
            new(Guid.Parse("01a25604-9bf8-75aa-a7f7-c5bfdad2c15a"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu kayıt dev'de yok, yalnızca Bolt'ta kalmış; gönderilemez, Bolt'tan silinebilir."),
            new(Guid.Parse("01a25604-9bf9-79d9-9f90-d782df540055"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This record no longer exists in dev and is only left in Bolt; it cannot be sent, it can be deleted from Bolt."),
            new(Guid.Parse("01a25604-9bfa-7107-b11e-66817abc4e9e"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "هذا السجل غير موجود في بيئة التطوير ومتبقٍ في Bolt فقط؛ لا يمكن إرساله، ويمكن حذفه من Bolt."),
            new(Guid.Parse("01a25604-9bfb-7ad0-9174-521bf13e120e"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Dieser Datensatz existiert in Dev nicht mehr und ist nur noch in Bolt vorhanden; er kann nicht gesendet, aber aus Bolt gelöscht werden."),
            new(Guid.Parse("01a25604-9bfc-7c0e-a28f-d316270baaaf"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Этой записи больше нет в dev, она осталась только в Bolt; её нельзя отправить, но можно удалить из Bolt."),
            new(Guid.Parse("01a25604-9bfd-701a-b9d8-cb14fd13ae40"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此记录在开发环境中已不存在，仅残留在 Bolt 中；无法发送，可从 Bolt 删除。"),
            new(Guid.Parse("01a25604-9bfe-792d-988d-af5c0a1a399a"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Este registro ya no existe en dev y solo queda en Bolt; no se puede enviar, se puede eliminar de Bolt."),
            new(Guid.Parse("01a25604-9bff-7cc1-8e10-05ec434598cb"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Cet enregistrement n'existe plus en dev et ne reste que dans Bolt ; il ne peut pas être envoyé, il peut être supprimé de Bolt."),
            new(Guid.Parse("01a25604-9c00-7ad3-8328-29c3283cf5e2"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Este registro não existe mais em dev e só ficou no Bolt; não pode ser enviado, pode ser excluído do Bolt."),
            new(Guid.Parse("01a25604-9c01-7823-8d1c-6dbde7ce617d"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu yozuv devda yo'q, faqat Boltda qolgan; uni yuborib bo'lmaydi, Boltdan o'chirish mumkin."),
            new(Guid.Parse("01a25604-9c02-76c8-8955-777a463b26f5"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu qeyd dev-də yoxdur, yalnız Bolt-da qalıb; göndərilə bilməz, Bolt-dan silinə bilər.")
        ]),
        new(Guid.Parse("01a25604-9c0f-71dc-8782-e8abfd083701"), "bolt_compare_item_not_bolt_only",
        [
            new(Guid.Parse("01a25604-9c04-72a4-9c81-5e05090800c1"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Yalnızca dev'de olmayıp Bolt'ta kalmış kayıtlar Bolt'tan silinebilir."),
            new(Guid.Parse("01a25604-9c05-7153-99b6-d96da8a0570b"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Only records that are missing in dev and left in Bolt can be deleted from Bolt."),
            new(Guid.Parse("01a25604-9c06-7064-a217-78c8dbaa7143"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "يمكن حذف السجلات غير الموجودة في بيئة التطوير والمتبقية في Bolt فقط من Bolt."),
            new(Guid.Parse("01a25604-9c07-708e-8a99-475289686652"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Nur Datensätze, die in Dev fehlen und in Bolt verblieben sind, können aus Bolt gelöscht werden."),
            new(Guid.Parse("01a25604-9c08-753e-9b1b-7dd15eceebac"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Из Bolt можно удалять только записи, которых нет в dev и которые остались в Bolt."),
            new(Guid.Parse("01a25604-9c09-70ae-b15c-9d26cdba804f"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "只有开发环境中不存在且残留在 Bolt 中的记录才能从 Bolt 删除。"),
            new(Guid.Parse("01a25604-9c0a-7572-b619-0af486c93fb4"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Solo se pueden eliminar de Bolt los registros que faltan en dev y quedaron en Bolt."),
            new(Guid.Parse("01a25604-9c0b-7821-b344-67db2ef1fff5"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Seuls les enregistrements absents de dev et restés dans Bolt peuvent être supprimés de Bolt."),
            new(Guid.Parse("01a25604-9c0c-7ed8-9ea1-3b1545a5fa28"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Somente registros ausentes em dev e que ficaram no Bolt podem ser excluídos do Bolt."),
            new(Guid.Parse("01a25604-9c0d-7da1-9556-fe820ab40b84"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Faqat devda bo'lmagan va Boltda qolgan yozuvlarni Boltdan o'chirish mumkin."),
            new(Guid.Parse("01a25604-9c0e-7429-9f3d-825a33216165"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Yalnız dev-də olmayan və Bolt-da qalan qeydlər Bolt-dan silinə bilər.")
        ])
    ];

    public IReadOnlyList<BiUMTranslationSeed> Translations => Seeds;
}