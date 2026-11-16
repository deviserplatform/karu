UPDATE catalogue_product SET price = 0
WHERE price >= @minPrice
