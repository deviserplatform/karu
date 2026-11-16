select b.name as brand, count(p.id) as Products, avg(p.price) as "averagePrice"
from catalogue_product p join catalogue_brand b on b.id = p.brand_id
where p.deleted_at is null and b.deleted_at is null and p.price >= @minPrice
group by b.name
order by b.name
