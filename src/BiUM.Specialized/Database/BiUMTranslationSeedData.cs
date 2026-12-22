using System;
using System.Collections.Generic;

namespace BiUM.Specialized.Database;

internal static class BiUMTranslationSeedData
{
    public static IReadOnlyList<BiUMTranslationSeed> Translations { get; } =
    [
        new(Guid.Parse("01a25592-1a87-76da-a598-46cb1474c8bf"), "redis_admin_disabled",
        [
            new(Guid.Parse("01a25592-1a87-77f1-aeb9-b621975ab36f"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Redis yönetimi bu serviste açık değil."),
            new(Guid.Parse("01a25592-1a87-748b-a171-813ea4a482e8"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Redis administration is not enabled on this service."),
            new(Guid.Parse("01a25592-1a87-7015-9400-5a2f4851f5ff"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "إدارة Redis غير مفعّلة في هذه الخدمة."),
            new(Guid.Parse("01a25592-1a87-7f2b-a968-5a1bc9e24021"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Die Redis-Verwaltung ist für diesen Dienst nicht aktiviert."),
            new(Guid.Parse("01a25592-1a87-7560-8abf-73ae939a9cbe"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Администрирование Redis не включено для этого сервиса."),
            new(Guid.Parse("01a25592-1a87-7b17-a047-5bee3c9eefef"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此服务未启用 Redis 管理。"),
            new(Guid.Parse("01a25592-1a87-7053-820b-c9f82a6ce93c"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "La administración de Redis no está habilitada en este servicio."),
            new(Guid.Parse("01a25592-1a87-7dd6-8262-a245abf70240"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "L'administration Redis n'est pas activée sur ce service."),
            new(Guid.Parse("01a25592-1a87-7be6-8ac5-85755a4d25ff"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "A administração do Redis não está habilitada neste serviço."),
            new(Guid.Parse("01a25592-1a87-7b83-b719-41d80bc74a1c"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu xizmatda Redis boshqaruvi yoqilmagan."),
            new(Guid.Parse("01a25592-1a87-7cfc-bf48-6c6535c64143"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu xidmətdə Redis idarəetməsi aktiv deyil.")
        ]),
        new(Guid.Parse("01a25592-1a87-782d-b99a-4cee066a163f"), "redis_admin_system_tenant_required",
        [
            new(Guid.Parse("01a25592-1a87-74d2-9e6c-9e665f08857c"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Redis yönetimi yalnızca System tenant'ı ile yapılabilir."),
            new(Guid.Parse("01a25592-1a87-77da-8432-58f5ca0a2d18"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Redis administration can only be performed with the System tenant."),
            new(Guid.Parse("01a25592-1a87-76fe-b809-a8bff722212f"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن إدارة Redis إلا باستخدام مستأجر System."),
            new(Guid.Parse("01a25592-1a87-73fb-9777-fe74634a5ce1"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Die Redis-Verwaltung ist nur mit dem System-Mandanten möglich."),
            new(Guid.Parse("01a25592-1a87-7daa-9c1c-bbfcd0b65e5b"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Администрирование Redis доступно только арендатору System."),
            new(Guid.Parse("01a25592-1a87-7e25-8652-760e24f18204"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "只能使用 System 租户进行 Redis 管理。"),
            new(Guid.Parse("01a25592-1a87-7463-91e5-d124b2b7260b"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "La administración de Redis solo se puede realizar con el inquilino System."),
            new(Guid.Parse("01a25592-1a87-71d3-bfc0-5a39805962f4"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "L'administration Redis n'est possible qu'avec le locataire System."),
            new(Guid.Parse("01a25592-1a87-7487-8ccc-89104db3b2d6"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "A administração do Redis só pode ser feita com o tenant System."),
            new(Guid.Parse("01a25592-1a87-73f1-939e-8cc711ef7a98"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Redis boshqaruvini faqat System tenanti bilan bajarish mumkin."),
            new(Guid.Parse("01a25592-1a87-7ef7-bfa3-7ba090c6f92b"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Redis idarəetməsi yalnız System tenantı ilə edilə bilər.")
        ]),
        new(Guid.Parse("01a25592-1a87-7fb8-9353-2fa11ebc58a9"), "redis_key_not_found",
        [
            new(Guid.Parse("01a25592-1a87-78db-8b9e-48cbe97b0612"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Redis anahtarı bulunamadı."),
            new(Guid.Parse("01a25592-1a87-771b-92f4-5114c66e1d97"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Redis key not found."),
            new(Guid.Parse("01a25592-1a87-73a3-bc3d-b3e47f919bdd"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لم يتم العثور على مفتاح Redis."),
            new(Guid.Parse("01a25592-1a87-7f29-8ae8-8ad9c96da096"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Redis-Schlüssel wurde nicht gefunden."),
            new(Guid.Parse("01a25592-1a87-7227-afdd-9ebfbde8d02f"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Ключ Redis не найден."),
            new(Guid.Parse("01a25592-1a87-7f8b-ad2d-4aace37c93c7"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "未找到 Redis 键。"),
            new(Guid.Parse("01a25592-1a87-70c2-a567-8d05493f5501"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "No se encontró la clave de Redis."),
            new(Guid.Parse("01a25592-1a87-7f78-a7fd-777cce16d347"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Clé Redis introuvable."),
            new(Guid.Parse("01a25592-1a87-7580-8d01-40fecaec47ff"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Chave do Redis não encontrada."),
            new(Guid.Parse("01a25592-1a87-7c49-8b91-9c2486d364e5"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Redis kaliti topilmadi."),
            new(Guid.Parse("01a25592-1a87-72b5-83f5-635ed0011ca3"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Redis açarı tapılmadı.")
        ]),
        new(Guid.Parse("01a25592-1a87-78d8-ac68-29ecbf6c6de1"), "redis_key_protected",
        [
            new(Guid.Parse("01a25592-1a87-74e9-bbd3-f1c6a5276e92"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu Redis anahtarı korumalıdır; değiştirilemez veya silinemez."),
            new(Guid.Parse("01a25592-1a87-7d40-ba77-1d99d139bddf"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This Redis key is protected and cannot be changed or deleted."),
            new(Guid.Parse("01a25592-1a87-7711-9f5f-3110225bbc8e"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "مفتاح Redis هذا محمي ولا يمكن تغييره أو حذفه."),
            new(Guid.Parse("01a25592-1a87-7712-aea0-9fbe1cf2e6aa"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Dieser Redis-Schlüssel ist geschützt und kann nicht geändert oder gelöscht werden."),
            new(Guid.Parse("01a25592-1a87-7b5c-b51b-1ede570f8cee"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Этот ключ Redis защищён и не может быть изменён или удалён."),
            new(Guid.Parse("01a25592-1a87-7465-82ec-e04c3d72c9b6"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此 Redis 键受保护，无法修改或删除。"),
            new(Guid.Parse("01a25592-1a87-78e4-8b53-47170dd89f10"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Esta clave de Redis está protegida y no se puede modificar ni eliminar."),
            new(Guid.Parse("01a25592-1a87-72cf-b310-a7afb9cfd259"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Cette clé Redis est protégée et ne peut pas être modifiée ni supprimée."),
            new(Guid.Parse("01a25592-1a87-794f-b7c5-6871cb6172fa"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Esta chave do Redis é protegida e não pode ser alterada nem excluída."),
            new(Guid.Parse("01a25592-1a87-790f-9eb4-3eea1a105a3b"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu Redis kaliti himoyalangan; uni o'zgartirib yoki o'chirib bo'lmaydi."),
            new(Guid.Parse("01a25592-1a87-70c2-9eb3-cc22961c1823"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu Redis açarı qorunur; dəyişdirilə və ya silinə bilməz.")
        ]),
        new(Guid.Parse("01a25592-1a87-741b-9f72-3363f5dd5e7f"), "redis_value_not_editable",
        [
            new(Guid.Parse("01a25592-1a87-789c-a1b8-55e28b9cf923"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu anahtarın değeri düzenlenemez; yalnızca string değerler ve hash alanları düzenlenebilir."),
            new(Guid.Parse("01a25592-1a87-7435-b966-58da4270cb95"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This key's value cannot be edited; only string values and hash fields can be edited."),
            new(Guid.Parse("01a25592-1a87-70c0-99b3-e94189a7bd36"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن تعديل قيمة هذا المفتاح؛ يمكن تعديل القيم النصية وحقول hash فقط."),
            new(Guid.Parse("01a25592-1a87-7c3b-aae4-cfd6263dbc69"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Der Wert dieses Schlüssels kann nicht bearbeitet werden; nur String-Werte und Hash-Felder sind bearbeitbar."),
            new(Guid.Parse("01a25592-1a87-7ddc-84a3-038f77fcbdb2"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Значение этого ключа нельзя изменить; редактировать можно только строковые значения и поля hash."),
            new(Guid.Parse("01a25592-1a87-7c07-a9be-6fd606ef98f2"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "无法编辑此键的值；只能编辑字符串值和 hash 字段。"),
            new(Guid.Parse("01a25592-1a87-797d-b0be-32a643fe8207"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "El valor de esta clave no se puede editar; solo se pueden editar valores string y campos hash."),
            new(Guid.Parse("01a25592-1a87-765f-9395-31efd504e618"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "La valeur de cette clé ne peut pas être modifiée ; seules les valeurs string et les champs hash sont modifiables."),
            new(Guid.Parse("01a25592-1a87-75b3-b57e-e0d62447c0b4"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O valor desta chave não pode ser editado; apenas valores string e campos hash podem ser editados."),
            new(Guid.Parse("01a25592-1a87-7617-9355-b79ff65621a6"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu kalit qiymatini tahrirlab bo'lmaydi; faqat string qiymatlar va hash maydonlari tahrirlanadi."),
            new(Guid.Parse("01a25592-1a87-718a-81b5-9fabff66f47c"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu açarın dəyəri redaktə edilə bilməz; yalnız string dəyərlər və hash sahələri redaktə olunur.")
        ]),
        new(Guid.Parse("01a25592-1a87-7e1a-abf3-31ee5859b0ba"), "redis_ttl_invalid",
        [
            new(Guid.Parse("01a25592-1a87-7ff3-8daa-e1b81b0ebe60"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "TTL sıfırdan büyük olmalıdır; süresiz yapmak için boş bırakın."),
            new(Guid.Parse("01a25592-1a87-7d6b-a202-65f81b0cc20d"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "TTL must be greater than zero; leave it empty to make the key persistent."),
            new(Guid.Parse("01a25592-1a87-7223-80ad-d50248ce0dc9"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "يجب أن تكون مدة TTL أكبر من صفر؛ اتركها فارغة لجعل المفتاح دائمًا."),
            new(Guid.Parse("01a25592-1a87-72fb-9fb0-5765afb3b7ba"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "TTL muss größer als null sein; leer lassen, um den Schlüssel dauerhaft zu machen."),
            new(Guid.Parse("01a25592-1a87-7d2a-8863-1cdcb021a2a6"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "TTL должен быть больше нуля; оставьте пустым, чтобы сделать ключ бессрочным."),
            new(Guid.Parse("01a25592-1a87-72cc-9154-7beefeeca1b4"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "TTL 必须大于零；留空则使键永久有效。"),
            new(Guid.Parse("01a25592-1a87-7739-abb4-35dc3d876392"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "El TTL debe ser mayor que cero; déjelo vacío para que la clave sea permanente."),
            new(Guid.Parse("01a25592-1a87-7926-af84-4c70edf08c85"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Le TTL doit être supérieur à zéro ; laissez-le vide pour rendre la clé permanente."),
            new(Guid.Parse("01a25592-1a87-7d9b-85b9-04db98b81058"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "O TTL deve ser maior que zero; deixe vazio para tornar a chave permanente."),
            new(Guid.Parse("01a25592-1a87-739e-ba70-cfbaa245fc49"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "TTL noldan katta bo'lishi kerak; kalitni muddatsiz qilish uchun bo'sh qoldiring."),
            new(Guid.Parse("01a25592-1a87-76d2-8b25-394be4ca3420"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "TTL sıfırdan böyük olmalıdır; açarı müddətsiz etmək üçün boş buraxın.")
        ]),
        new(Guid.Parse("01a25592-1a87-7885-b128-54b7843349e9"), "redis_delete_pattern_invalid",
        [
            new(Guid.Parse("01a25592-1a87-7d45-b07c-cdaf88ec851c"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Toplu silme için geçerli bir desen girin; yalnızca * veya ? içeren desenlere izin verilmez."),
            new(Guid.Parse("01a25592-1a87-7106-903d-232a21b866b0"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Enter a valid pattern for bulk delete; patterns consisting only of * or ? are not allowed."),
            new(Guid.Parse("01a25592-1a87-7a52-b5dc-b83b78fa22e7"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "أدخل نمطًا صالحًا للحذف الجماعي؛ لا يُسمح بالأنماط المكونة من * أو ? فقط."),
            new(Guid.Parse("01a25592-1a87-7cc3-9587-977c87f45158"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Geben Sie ein gültiges Muster für das Massenlöschen ein; Muster nur aus * oder ? sind nicht erlaubt."),
            new(Guid.Parse("01a25592-1a87-7010-99d8-6b32848baf6e"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Введите корректный шаблон для массового удаления; шаблоны только из * или ? не допускаются."),
            new(Guid.Parse("01a25592-1a87-7493-8d64-65f7e37bdd07"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "请输入有效的批量删除模式；不允许仅由 * 或 ? 组成的模式。"),
            new(Guid.Parse("01a25592-1a87-7d0a-b9b1-5914de98ed47"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Introduzca un patrón válido para el borrado masivo; no se permiten patrones formados solo por * o ?."),
            new(Guid.Parse("01a25592-1a87-78f9-8857-e3bae792cad1"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Saisissez un motif valide pour la suppression groupée ; les motifs composés uniquement de * ou ? ne sont pas autorisés."),
            new(Guid.Parse("01a25592-1a87-75ce-8c96-de5013e8bd8a"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Informe um padrão válido para exclusão em massa; padrões compostos apenas por * ou ? não são permitidos."),
            new(Guid.Parse("01a25592-1a87-74f1-9235-754ebf0b18f2"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Ommaviy o'chirish uchun to'g'ri shablon kiriting; faqat * yoki ? dan iborat shablonlarga ruxsat berilmaydi."),
            new(Guid.Parse("01a25592-1a87-7d05-b692-4916eba26b54"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Kütləvi silmə üçün düzgün şablon daxil edin; yalnız * və ya ? -dən ibarət şablonlara icazə verilmir.")
        ]),
        new(Guid.Parse("01a2965a-fd35-745a-a679-b8667e2b3a0b"), "dynamic_api_code_already_exists",
        [
            new(Guid.Parse("01a2965a-fd35-758f-9664-476b92a03944"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu kod başka bir Dynamic API tarafından kullanılıyor."),
            new(Guid.Parse("01a2965a-fd35-77e1-93e9-8e0b8a0d33e8"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This code is already used by another Dynamic API."),
            new(Guid.Parse("01a2965a-fd35-7d4c-a761-92eb43bac329"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "هذا الرمز مستخدم بالفعل من قبل واجهة Dynamic API أخرى."),
            new(Guid.Parse("01a2965a-fd35-70c8-925b-e48868e83bb9"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Dieser Code wird bereits von einer anderen Dynamic API verwendet."),
            new(Guid.Parse("01a2965a-fd35-705a-8630-c5001fffc902"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Этот код уже используется другим Dynamic API."),
            new(Guid.Parse("01a2965a-fd35-7cf0-bf0e-f663a5fc8d8c"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此代码已被另一个 Dynamic API 使用。"),
            new(Guid.Parse("01a2965a-fd35-7f6e-a0ea-647958c188d0"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Este código ya lo utiliza otra Dynamic API."),
            new(Guid.Parse("01a2965a-fd35-7c67-ba3c-66ed984ada8d"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Ce code est déjà utilisé par une autre Dynamic API."),
            new(Guid.Parse("01a2965a-fd35-7516-9342-ea8d2ed21d2a"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Este código já é usado por outra Dynamic API."),
            new(Guid.Parse("01a2965a-fd35-7b70-bef3-afb6f22d7727"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu kod boshqa Dynamic API tomonidan allaqachon ishlatilmoqda."),
            new(Guid.Parse("01a2965a-fd35-7308-82d5-509aa8d5b4b6"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu kod artıq başqa Dynamic API tərəfindən istifadə olunur.")
        ])
    ];
}

public sealed record BiUMTranslationSeed(Guid Id, string Code, IReadOnlyList<BiUMTranslationDetailSeed> Details);

public sealed record BiUMTranslationDetailSeed(Guid Id, Guid LanguageId, string Text);