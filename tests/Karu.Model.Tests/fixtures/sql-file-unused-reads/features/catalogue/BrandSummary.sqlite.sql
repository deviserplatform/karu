select p.name as brand, count(p.id) as products, avg(p.price) as average_price
from catalogue_product p
where p.price >= @minPrice
group by p.name
