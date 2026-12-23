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
        ]),
        new(Guid.Parse("01a2a2fa-1afc-7cf4-9f57-4794c47bc9ed"), "dynamic_api_inactive",
        [
            new(Guid.Parse("01a2a2fa-1afc-734d-9ada-f057b47bb494"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Bu Dynamic API pasif durumda."),
            new(Guid.Parse("01a2a2fa-1afc-759c-812b-f415d8488af5"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "This Dynamic API is inactive."),
            new(Guid.Parse("01a2a2fa-1afc-778b-8cb0-684db5ae2cbd"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "واجهة Dynamic API هذه غير نشطة."),
            new(Guid.Parse("01a2a2fa-1afc-76c0-8500-5ea766372c82"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Diese Dynamic API ist inaktiv."),
            new(Guid.Parse("01a2a2fa-1afc-71c2-8880-7915194ab726"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Этот Dynamic API неактивен."),
            new(Guid.Parse("01a2a2fa-1afc-7348-97e5-364d4088a960"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "此 Dynamic API 处于停用状态。"),
            new(Guid.Parse("01a2a2fa-1afc-7d24-a1b7-739858ea755f"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Esta Dynamic API está inactiva."),
            new(Guid.Parse("01a2a2fa-1afc-79e0-a8b4-fe020b5a3d38"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Cette Dynamic API est inactive."),
            new(Guid.Parse("01a2a2fa-1afc-7d61-8b9e-66cee26fd5a5"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Esta Dynamic API está inativa."),
            new(Guid.Parse("01a2a2fa-1afc-7401-937f-e1218f252d9d"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Bu Dynamic API faol emas."),
            new(Guid.Parse("01a2a2fa-1afc-7754-b1ed-9550ea953357"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Bu Dynamic API passivdir.")
        ]),
        new(Guid.Parse("01a2a2fa-1afc-7380-bd15-c54f68d64805"), "dynamic_api_db_write_not_allowed",
        [
            new(Guid.Parse("01a2a2fa-1afc-7a07-947d-c0267986ed34"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Dynamic API içinde ctx.Db ile veri yazılamaz; yazma işlemleri için ctx.Entity kullanın."),
            new(Guid.Parse("01a2a2fa-1afc-70f4-a5fa-0205d3012136"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Data cannot be written through ctx.Db in a Dynamic API; use ctx.Entity for writes."),
            new(Guid.Parse("01a2a2fa-1afc-7305-989e-395faa1e940a"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يمكن كتابة البيانات عبر ctx.Db في Dynamic API؛ استخدم ctx.Entity للكتابة."),
            new(Guid.Parse("01a2a2fa-1afc-7c83-80ce-ea8fd4772d17"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "In einer Dynamic API können über ctx.Db keine Daten geschrieben werden; verwenden Sie ctx.Entity für Schreibvorgänge."),
            new(Guid.Parse("01a2a2fa-1afc-76fc-b8b2-c719c3fe6877"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "В Dynamic API нельзя записывать данные через ctx.Db; для записи используйте ctx.Entity."),
            new(Guid.Parse("01a2a2fa-1afc-781a-9b6e-0bd3a3e36543"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "Dynamic API 中不能通过 ctx.Db 写入数据；写入请使用 ctx.Entity。"),
            new(Guid.Parse("01a2a2fa-1afc-725f-b016-07450abe1e4e"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "En una Dynamic API no se pueden escribir datos mediante ctx.Db; use ctx.Entity para las escrituras."),
            new(Guid.Parse("01a2a2fa-1afc-7e89-a5f6-2e408001e9f0"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Dans une Dynamic API, les données ne peuvent pas être écrites via ctx.Db ; utilisez ctx.Entity pour les écritures."),
            new(Guid.Parse("01a2a2fa-1afc-7792-b497-7c64c540edb4"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Em uma Dynamic API não é possível gravar dados via ctx.Db; use ctx.Entity para gravações."),
            new(Guid.Parse("01a2a2fa-1afc-74f4-b763-5e61ab350d03"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Dynamic API ichida ctx.Db orqali ma'lumot yozib bo'lmaydi; yozish uchun ctx.Entity dan foydalaning."),
            new(Guid.Parse("01a2a2fa-1afc-7028-aa40-0a6b9a384dfa"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Dynamic API daxilində ctx.Db ilə məlumat yazmaq olmaz; yazmaq üçün ctx.Entity istifadə edin.")
        ]),
        new(Guid.Parse("01a2a2fa-1afc-7fcb-8061-768e5de29d12"), "dynamic_api_version_not_found",
        [
            new(Guid.Parse("01a2a2fa-1afc-7383-9d11-36aae6b607a9"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Dynamic API sürümü bulunamadı."),
            new(Guid.Parse("01a2a2fa-1afc-7515-8d5c-72319193bddc"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Dynamic API version not found."),
            new(Guid.Parse("01a2a2fa-1afc-7d39-953f-97a370dc9c12"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لم يتم العثور على إصدار Dynamic API."),
            new(Guid.Parse("01a2a2fa-1afc-7fe6-9573-3c512b4fd176"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Die Dynamic-API-Version wurde nicht gefunden."),
            new(Guid.Parse("01a2a2fa-1afc-72d8-a53f-2074a8819804"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Версия Dynamic API не найдена."),
            new(Guid.Parse("01a2a2fa-1afc-7fd9-91e0-b05a580380e2"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "未找到 Dynamic API 版本。"),
            new(Guid.Parse("01a2a2fa-1afc-7cd7-9d9a-28880de0a14a"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "No se encontró la versión de la Dynamic API."),
            new(Guid.Parse("01a2a2fa-1afc-72f5-811f-8fbbcc8f36e4"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Version de la Dynamic API introuvable."),
            new(Guid.Parse("01a2a2fa-1afc-793a-aaef-1c83baec4106"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Versão da Dynamic API não encontrada."),
            new(Guid.Parse("01a2a2fa-1afc-7f7c-b41b-2faabded792b"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Dynamic API versiyasi topilmadi."),
            new(Guid.Parse("01a2a2fa-1afc-792a-b8fc-290e272fa65c"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Dynamic API versiyası tapılmadı.")
        ]),
        new(Guid.Parse("01a2a2fa-1afc-711f-87fd-520f10eae277"), "dynamic_api_test_busy",
        [
            new(Guid.Parse("01a2a2fa-1afc-7563-ac7c-2b62147e0d63"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Şu anda çok sayıda Dynamic API testi çalışıyor; lütfen biraz sonra tekrar deneyin."),
            new(Guid.Parse("01a2a2fa-1afc-7c1b-90a4-8c84857746f9"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "Too many Dynamic API tests are running right now; please try again shortly."),
            new(Guid.Parse("01a2a2fa-1afc-70a3-8113-e00916cf2a91"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "يتم حاليًا تشغيل عدد كبير من اختبارات Dynamic API؛ يرجى المحاولة مرة أخرى بعد قليل."),
            new(Guid.Parse("01a2a2fa-1afc-7618-9c54-01ae690097e5"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Derzeit laufen zu viele Dynamic-API-Tests; bitte versuchen Sie es in Kürze erneut."),
            new(Guid.Parse("01a2a2fa-1afc-7f76-957d-68d5ff387c1c"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Сейчас выполняется слишком много тестов Dynamic API; повторите попытку чуть позже."),
            new(Guid.Parse("01a2a2fa-1afc-7d34-8cc9-e1ad65fca0cd"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "当前正在运行的 Dynamic API 测试过多，请稍后重试。"),
            new(Guid.Parse("01a2a2fa-1afc-73de-9586-23812456fda3"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Hay demasiadas pruebas de Dynamic API en ejecución; inténtelo de nuevo en breve."),
            new(Guid.Parse("01a2a2fa-1afc-70d1-96aa-2921b595ed54"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Trop de tests de Dynamic API sont en cours ; veuillez réessayer dans un instant."),
            new(Guid.Parse("01a2a2fa-1afc-73b6-9c21-c5bad830981d"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Há muitos testes de Dynamic API em execução; tente novamente em instantes."),
            new(Guid.Parse("01a2a2fa-1afc-7835-adb9-05b897bcb2b4"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Hozir juda ko'p Dynamic API testlari ishlamoqda; birozdan so'ng qayta urinib ko'ring."),
            new(Guid.Parse("01a2a2fa-1afc-7ae2-9f41-01df9c96c0e2"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Hazırda çoxlu Dynamic API testi işləyir; bir az sonra yenidən cəhd edin.")
        ]),
        new(Guid.Parse("01a2a2fa-1afc-7108-a97d-c9542513cae4"), "dynamic_api_test_http_not_mocked",
        [
            new(Guid.Parse("01a2a2fa-1afc-76eb-ac66-c87d7b481432"), Guid.Parse("c7b4e773-c3c7-5923-a931-d3f3d6fc66d3"), "Test sırasında dış HTTP çağrısı yapılamaz; bu çağrı için sahte yanıt (mock) tanımlayın."),
            new(Guid.Parse("01a2a2fa-1afc-71ab-98af-de10603c22dc"), Guid.Parse("cb22c1d7-bd52-5dd9-8b31-0031b4a53880"), "External HTTP calls are not made during a test; define a mock response for this call."),
            new(Guid.Parse("01a2a2fa-1afc-714f-9f57-87766d8eefad"), Guid.Parse("df56d15e-ba49-53d3-b950-c4ce9df0e661"), "لا يتم إجراء استدعاءات HTTP خارجية أثناء الاختبار؛ عرّف استجابة وهمية (mock) لهذا الاستدعاء."),
            new(Guid.Parse("01a2a2fa-1afc-7ef2-a229-a46d9d6da71d"), Guid.Parse("1b4f36bb-08a8-4e86-a6d2-3a3f09a71bb3"), "Während eines Tests werden keine externen HTTP-Aufrufe ausgeführt; definieren Sie für diesen Aufruf eine Mock-Antwort."),
            new(Guid.Parse("01a2a2fa-1afc-7892-97db-f0d6ed9626e2"), Guid.Parse("6c2c103f-fe48-44fa-96b0-f1c4573eb66a"), "Во время теста внешние HTTP-вызовы не выполняются; задайте для этого вызова фиктивный ответ (mock)."),
            new(Guid.Parse("01a2a2fa-1afc-7f5c-8746-847539e551d3"), Guid.Parse("aaa632ff-d69e-46c3-844b-7ea88e229d46"), "测试期间不会发起外部 HTTP 调用；请为此调用定义模拟响应（mock）。"),
            new(Guid.Parse("01a2a2fa-1afc-7ff1-a2b0-e92a3aa502d8"), Guid.Parse("4759c07d-9e22-44bd-ade4-fca41b1b5831"), "Durante una prueba no se realizan llamadas HTTP externas; defina una respuesta simulada (mock) para esta llamada."),
            new(Guid.Parse("01a2a2fa-1afc-7bc2-a04f-5730f7663529"), Guid.Parse("4c535b36-8f76-4b95-a7a8-8dfab562a216"), "Aucun appel HTTP externe n'est effectué pendant un test ; définissez une réponse simulée (mock) pour cet appel."),
            new(Guid.Parse("01a2a2fa-1afc-7741-bef2-69014f7e1b74"), Guid.Parse("877382b9-edf0-4924-9207-436329e6eb80"), "Chamadas HTTP externas não são feitas durante o teste; defina uma resposta simulada (mock) para esta chamada."),
            new(Guid.Parse("01a2a2fa-1afc-7e25-8870-0ef0c0deee3f"), Guid.Parse("350eb5d1-da54-45fc-8737-231afdb965e8"), "Test vaqtida tashqi HTTP chaqiruvlari bajarilmaydi; bu chaqiruv uchun soxta javob (mock) belgilang."),
            new(Guid.Parse("01a2a2fa-1afc-7135-b535-1f5f1f147732"), Guid.Parse("019d76d0-eaa4-7979-adba-a508de840b02"), "Test zamanı xarici HTTP çağırışları edilmir; bu çağırış üçün saxta cavab (mock) təyin edin.")
        ])
    ];
}

public sealed record BiUMTranslationSeed(Guid Id, string Code, IReadOnlyList<BiUMTranslationDetailSeed> Details);

public sealed record BiUMTranslationDetailSeed(Guid Id, Guid LanguageId, string Text);