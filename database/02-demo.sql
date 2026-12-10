BEGIN;

INSERT INTO roles VALUES (1, 'user'), (2, 'admin');
INSERT INTO order_statuses VALUES
    (1, 'Оформлен'), (2, 'В обработке'), (3, 'Передан в доставку'),
    (4, 'Готов к выдаче'), (5, 'Получен'), (6, 'Отменён');

INSERT INTO categories(name) VALUES ('Продукты'), ('Электроника'), ('Дом и уют');
INSERT INTO pickup_points(name, address) VALUES
    ('ПВЗ «Центральный»', 'Москва, ул. Тверская, 12'),
    ('ПВЗ «Парковый»', 'Москва, ул. Сокольнический Вал, 1Б');

INSERT INTO products(category_id, name, description, image_file, price, stock, units_per_pack)
VALUES
    ((SELECT id FROM categories WHERE name = 'Продукты'), 'Камамбер', 'Мягкий сыр с белой корочкой, 125 г.', 'camembert.jpg', 499, 24, 1),
    ((SELECT id FROM categories WHERE name = 'Электроника'), 'Механическая клавиатура', 'Компактная проводная клавиатура с русской раскладкой.', 'keyboard.jpg', 3490, 3, 1),
    ((SELECT id FROM categories WHERE name = 'Дом и уют'), 'Керамическая кружка', 'Матовая керамика, объём 350 мл.', 'mug.jpg', 600, 12, 1),
    ((SELECT id FROM categories WHERE name = 'Продукты'), 'Зерновой кофе', 'Зерно средней обжарки, 250 г.', 'coffee.jpg', 790, 18, 1);

COMMIT;
