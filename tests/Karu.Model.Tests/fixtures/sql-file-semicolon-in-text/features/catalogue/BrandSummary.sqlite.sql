-- note; here
select b.name as brand, count(p.id) as products, avg(p.price) as average_price /* a ; b */
from catalogue_product p join catalogue_brand b on b.id = p.brand_id
where p.price >= @minPrice and b.name <> 'a;b'
group by b.name;
