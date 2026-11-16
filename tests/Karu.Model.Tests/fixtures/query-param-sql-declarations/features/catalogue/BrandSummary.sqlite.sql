select b.name as brand, count(p.id) as products, avg(p.price) as average_price
from catalogue_product p join catalogue_brand b on b.id = p.brand_id
where p.price >= @minPrice and p.brand_id = @brand and p.brand_id = @owner
group by b.name
