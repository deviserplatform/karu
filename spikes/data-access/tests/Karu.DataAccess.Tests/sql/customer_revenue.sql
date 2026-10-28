-- Developer-written query. Parameters and result columns are declared in orders.queries.yaml.
SELECT c.id                AS customerId,
       c.name              AS name,
       SUM(o.total)        AS revenue,
       COUNT(*)            AS orderCount,
       MAX(o.ordered_at)   AS lastOrderAt,
       MAX(c.vip)          AS vip
FROM orders o
JOIN customers c ON c.id = o.customer_id
WHERE o.ordered_at >= @since
  AND o.status <> 'Draft'
GROUP BY c.id, c.name
HAVING SUM(o.total) >= @minRevenue
ORDER BY revenue DESC, c.id
