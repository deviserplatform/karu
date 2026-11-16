select b.name as brand
from catalogue_brand b
where b.deleted_at is null and (@brand is null or b.name = @brand)
order by b.name
