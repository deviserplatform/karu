select count(b.id) as brands
from catalogue_brand b
where b.deleted_at is null
