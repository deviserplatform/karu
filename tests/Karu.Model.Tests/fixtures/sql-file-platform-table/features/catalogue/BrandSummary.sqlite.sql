select b.name as brand, count(p.id) as products, avg(p.price) as average_price
from catalogue_product p join catalogue_brand b on b.id = p.brand_id
where p.price >= @minPrice and p.name not in (select name from karu_user)
group by b.name
