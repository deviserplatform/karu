select count(c.id) as customers from customers_customer c where c.deleted_at is null
