-- Reklam kampanyası için günlük huni (canlı: psql -d triplecard). Günler UTC.
-- kurulum: o gün ilk kez görünen kurulum (InstallId; hesapsız oynayanlar da sayılır)
-- online: o kurulumlardan en az bir çevrimiçi maça girenler (herhangi bir gün)
-- ertesi_gun: kurulumdan bir gün sonra yine açanlar (D1)
-- hesap / hesap_us: o gün açılan hesaplar, ABD'den olanlar
-- kuyruk_sn: o gün kuyrukta ortalama bekleme (bütün oyuncular)
with first_seen as (
    select "InstallId", min("Day") as day from "UsageDays" group by 1
),
installs as (
    select f.day,
           count(*) as kurulum,
           count(*) filter (where exists (
               select 1 from "UsageDays" u
               where u."InstallId" = f."InstallId" and u."Mode" = 'online')) as online,
           count(*) filter (where exists (
               select 1 from "UsageDays" u
               where u."InstallId" = f."InstallId" and u."Day" = f.day + 1)) as ertesi_gun
    from first_seen f group by 1
),
accounts as (
    select ("CreatedAt" at time zone 'UTC')::date as day,
           count(*) as hesap,
           count(*) filter (where "CountryCode" = 'US') as hesap_us
    from "Users" group by 1
),
queue as (
    select "Day" as day, round(sum("Seconds")::numeric / nullif(sum("Entries"), 0)) as kuyruk_sn
    from "UsageDays" where "Mode" = 'queue' group by 1
)
select coalesce(i.day, a.day) as gun, coalesce(i.kurulum, 0) as kurulum, coalesce(i.online, 0) as online,
       coalesce(i.ertesi_gun, 0) as ertesi_gun, coalesce(a.hesap, 0) as hesap,
       coalesce(a.hesap_us, 0) as hesap_us, q.kuyruk_sn
from installs i
full join accounts a on a.day = i.day
left join queue q on q.day = coalesce(i.day, a.day)
order by 1;
