-- Original geometric layouts and generic system font stacks, no third-party artwork.
-- Run once after migrations. Never replace administrator revisions or retirements.
SET XACT_ABORT ON;
BEGIN TRANSACTION;
INSERT INTO [administration].[Catalog] ([Id],[Kind],[English],[Arabic],[Definition],[Published],[Version])
SELECT seed.Id, seed.Kind, seed.English, seed.Arabic, seed.Definition, 1, 1
FROM (VALUES
(N'652dd0f7-1e1c-5678-9521-ae0ce71349bc',N'theme',N'Romantic',N'رومانسي',N'{"background":"#fff5e3","text":"#794b36","font":"serif"}'),
(N'8b7c9e3a-7f3f-5c47-8d16-61b3ecf1c5e8',N'theme',N'Vintage',N'عتيق',N'{"background":"#f6e9db","text":"#643d2d","font":"serif"}'),
(N'c8f8dd55-f749-5736-a042-79c8c08b127e',N'theme',N'Minimal',N'بسيط',N'{"background":"#ffffff","text":"#30231c","font":"sans-serif"}'),
(N'fa907510-2a26-5ac1-8873-253a6dbe172c',N'theme',N'Luxury',N'فاخر',N'{"background":"#24150f","text":"#f0ca82","font":"serif"}'),
(N'087f3162-3464-527c-9a52-b3fbb422e38c',N'theme',N'Adventure',N'مغامرات',N'{"background":"#eaf2e1","text":"#45462e","font":"serif"}'),
(N'ab889bc3-f053-5ab2-95dc-60d0e0272a39',N'theme',N'Retro',N'ريترو',N'{"background":"#fff2d9","text":"#854400","font":"serif"}'),
(N'45f8546e-6185-57a0-8a93-5d7b9f2582b1',N'template',N'Full photo',N'صورة كاملة',N'{"id":"688ece95-5841-5dc9-bbf0-95bbf661591c","width":800,"height":1132,"elements":[{"id":"e831a6a0-0f62-506c-81f5-29f449ea20cc","kind":"placeholder","x":0,"y":0,"width":800,"height":1132,"layer":0}]}'),
(N'4a08e0aa-10d8-5e4a-901e-cea1190365b7',N'template',N'Photo and story',N'صورة ونص',N'{"id":"8ab30fa5-eb69-51ab-b900-0096410399aa","width":800,"height":1132,"elements":[{"id":"8e56f23e-f409-5cf3-9109-cd256927c739","kind":"placeholder","x":40,"y":40,"width":720,"height":660,"layer":0},{"id":"3be111d7-bac3-5237-9600-0fb291f58f31","kind":"text","x":40,"y":740,"width":720,"height":330,"layer":1}]}'),
(N'9f416b7c-72ed-5830-bbab-f83a30040ace',N'template',N'Collage',N'صور مجمعة',N'{"id":"30aab38e-90c9-59c7-9cf7-7185d6249aea","width":800,"height":1132,"elements":[{"id":"54191619-6898-5e18-8656-9bd1aa0a2864","kind":"placeholder","x":40,"y":40,"width":350,"height":510,"layer":0},{"id":"48e49948-6563-580b-a47f-a0cdcb4d6339","kind":"placeholder","x":410,"y":40,"width":350,"height":510,"layer":1},{"id":"e203c7bf-5a8a-54f8-8fc4-bdc5e2df435f","kind":"placeholder","x":40,"y":570,"width":350,"height":510,"layer":2},{"id":"ba1ed68b-18b4-5ffa-9d69-dec34804af83","kind":"placeholder","x":410,"y":570,"width":350,"height":510,"layer":3}]}'),
(N'ad86aa5f-0dfe-55d4-83a1-97e40b30db37',N'template',N'Letter',N'رسالة',N'{"id":"844f970d-1dee-51a5-b75f-d67f28135809","width":800,"height":1132,"elements":[{"id":"7881782d-fff8-5797-951e-8cdf2902cc21","kind":"text","x":90,"y":120,"width":620,"height":890,"layer":0}]}'),
(N'11824fc6-1d29-5169-8e2e-499dee58e9d7',N'template',N'Timeline',N'خط زمني',N'{"id":"cd025684-5e4b-542f-bc80-6fac28b202c3","width":800,"height":1132,"elements":[{"id":"4c2f828b-6453-54a1-b559-63ed8d5b86f2","kind":"placeholder","x":40,"y":40,"width":340,"height":460,"layer":0},{"id":"2f780c52-c56d-517c-8ec4-6e6a5a4dfeff","kind":"text","x":420,"y":40,"width":340,"height":460,"layer":1},{"id":"e71440ee-6753-51ae-ae55-2285201d144d","kind":"placeholder","x":420,"y":560,"width":340,"height":460,"layer":2},{"id":"cdeeeced-9900-558f-9a8d-b491895d0b94","kind":"text","x":40,"y":560,"width":340,"height":460,"layer":3}]}'),
(N'8fff0453-0107-5aed-9fe3-41d1c7c5317c',N'template',N'Chapter',N'فصل',N'{"id":"7de840ba-02fc-52b8-a0b0-4c1d07f049f7","width":800,"height":1132,"elements":[{"id":"b3d2053e-078a-580a-bbf8-324f267452c2","kind":"text","x":60,"y":410,"width":680,"height":300,"layer":0}]}'),
(N'e2174c15-916a-53ab-8096-225bd831ad46',N'frame',N'Oval',N'بيضاوي',N'{"id":"fa5bc8be-a91d-5397-bf2c-ef65d2d56657","kind":"frame","x":320,"y":480,"width":160,"height":160,"layer":8,"icon":"ellipse","color":"#794B36","animation":null}'),
(N'4c1e09db-1548-507e-a691-f1a340997eea',N'decoration',N'Star',N'نجمة',N'{"id":"7cfd7c34-7ec2-582e-af4d-d325a8f6982c","kind":"decoration","x":320,"y":480,"width":160,"height":160,"layer":8,"icon":"star","color":"#794B36","animation":null}'),
(N'f81fb20a-96cd-5ab8-826d-b94ae2441bc8',N'sticker',N'Heartbeat',N'نبض القلب',N'{"id":"c219ec79-6d63-5398-b008-312837b54fb4","kind":"sticker","x":320,"y":480,"width":160,"height":160,"layer":8,"icon":"heart","color":"#794B36","animation":"pulse"}'),
(N'2b422496-0e05-5260-8f54-d7645de9c398',N'background',N'Ivory',N'عاجي',N'#FFF5E3')
) AS seed(Id,Kind,English,Arabic,Definition)
WHERE NOT EXISTS (SELECT 1 FROM [administration].[Catalog] c WITH (UPDLOCK,HOLDLOCK)
    WHERE c.Id=seed.Id OR (c.Kind=seed.Kind AND (c.English=seed.English OR c.Arabic=seed.Arabic)));
COMMIT;
