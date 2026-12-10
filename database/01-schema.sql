BEGIN;

CREATE TABLE roles (
    id smallint PRIMARY KEY,
    code text NOT NULL UNIQUE
);

CREATE TABLE users (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    login text NOT NULL CHECK (char_length(login) BETWEEN 3 AND 40),
    password_hash text NOT NULL,
    role_id smallint NOT NULL REFERENCES roles(id)
);
CREATE UNIQUE INDEX users_login_lower ON users(lower(login));

CREATE TABLE categories (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name text NOT NULL UNIQUE CHECK (btrim(name) <> '')
);

CREATE TABLE products (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    category_id integer NOT NULL REFERENCES categories(id),
    name text NOT NULL CHECK (btrim(name) <> ''),
    description text NOT NULL,
    image_file text NOT NULL,
    price numeric(12,2) NOT NULL CHECK (price > 0),
    stock integer NOT NULL CHECK (stock >= 0),
    units_per_pack integer CHECK (units_per_pack > 0),
    is_active boolean NOT NULL DEFAULT true
);
CREATE INDEX products_category ON products(category_id);

CREATE TABLE carts (
    user_id integer PRIMARY KEY REFERENCES users(id)
);

CREATE TABLE cart_items (
    user_id integer REFERENCES carts(user_id) ON DELETE CASCADE,
    product_id integer REFERENCES products(id),
    quantity integer NOT NULL CHECK (quantity > 0),
    PRIMARY KEY (user_id, product_id)
);

CREATE TABLE favorites (
    user_id integer REFERENCES users(id),
    product_id integer REFERENCES products(id),
    PRIMARY KEY (user_id, product_id)
);

CREATE TABLE pickup_points (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name text NOT NULL CHECK (btrim(name) <> ''),
    address text NOT NULL UNIQUE CHECK (btrim(address) <> ''),
    is_active boolean NOT NULL DEFAULT true
);

CREATE TABLE order_statuses (
    id smallint PRIMARY KEY,
    name text NOT NULL UNIQUE
);

CREATE TABLE orders (
    id integer GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id integer NOT NULL REFERENCES users(id),
    created_at timestamptz NOT NULL DEFAULT now(),
    status_id smallint NOT NULL REFERENCES order_statuses(id),
    delivery_address text,
    pickup_point_id integer REFERENCES pickup_points(id),
    CHECK ((delivery_address IS NULL) <> (pickup_point_id IS NULL)),
    CHECK (delivery_address IS NULL OR btrim(delivery_address) <> '')
);
CREATE INDEX orders_user_date ON orders(user_id, created_at DESC, id DESC);

CREATE TABLE order_items (
    order_id integer REFERENCES orders(id),
    product_id integer REFERENCES products(id),
    quantity integer NOT NULL CHECK (quantity > 0),
    unit_price numeric(12,2) NOT NULL CHECK (unit_price > 0),
    PRIMARY KEY (order_id, product_id)
);

CREATE TABLE reviews (
    user_id integer REFERENCES users(id),
    product_id integer REFERENCES products(id),
    rating smallint NOT NULL CHECK (rating BETWEEN 1 AND 5),
    comment text NOT NULL CHECK (char_length(btrim(comment)) BETWEEN 1 AND 1000),
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (user_id, product_id)
);
CREATE INDEX reviews_product ON reviews(product_id);

COMMIT;
