# Order to Cash: current physical ERD

This view supplements the [generated sales data dictionary](data-dictionary.md#sales) and follows the [F5 sales DDL](../schema/04-sales.sql). See [the working weekly order report](../reports/o2c/README.md). The standalone [legacy drawing](o2c-er-diagram.svg) shows the first prototype, not the current schema.

```mermaid
erDiagram
    CUSTOMER ||--o{ SALES_ORDER : places
    EMPLOYEE ||--o{ SALES_ORDER : creates
    SALES_ORDER ||--o{ SALES_ORDER_LINE : contains
    ITEM ||--o{ SALES_ORDER_LINE : identifies
    SALES_ORDER_LINE ||--o{ SHIPMENT : ships
    STOCK_MOVEMENT ||--o| SHIPMENT : records
    STOCK_LOCATION ||--o{ STOCK_MOVEMENT : locates
    SALES_ORDER ||--o{ CUSTOMER_INVOICE : bills
    EMPLOYEE ||--o{ CUSTOMER_INVOICE : issues
    CUSTOMER_INVOICE ||--o{ CUSTOMER_INVOICE_LINE : contains
    SALES_ORDER_LINE ||--o{ CUSTOMER_INVOICE_LINE : billed_as
    CUSTOMER_INVOICE ||--o{ CUSTOMER_PAYMENT : receives
    EMPLOYEE ||--o{ CUSTOMER_PAYMENT : records
    CUSTOMER_INVOICE ||--o{ CREDIT_NOTE : credited_by
    EMPLOYEE ||--o{ CREDIT_NOTE : issues
    CREDIT_NOTE ||--o{ SALES_RETURN : records
    SALES_ORDER_LINE ||--o{ SALES_RETURN : returned_as
    STOCK_MOVEMENT ||--o| SALES_RETURN : records
    CUSTOMER_PAYMENT |o--o| CUSTOMER_PAYMENT : reversal
    CREDIT_NOTE |o--o| CREDIT_NOTE : reversal
    STOCK_LOCATION {
        integer location_id PK
    }
    STOCK_MOVEMENT {
        integer movement_id PK
        integer location_id FK
    }
    SALES_ORDER {
        integer order_id PK
        integer customer_id FK
        integer created_by FK
    }
    SALES_ORDER_LINE {
        integer order_line_id PK
        integer order_id FK
        integer item_id FK
    }
    CUSTOMER_INVOICE {
        integer invoice_id PK
        integer order_id FK
        integer issued_by FK
    }
    CUSTOMER_INVOICE_LINE {
        integer invoice_line_id PK
        integer invoice_id FK
        integer order_id FK
        integer order_line_id FK
        integer item_id FK
    }
    CUSTOMER_PAYMENT {
        integer payment_id PK
        integer invoice_id FK
        integer recorded_by FK
    }
    CREDIT_NOTE {
        integer credit_note_id PK
        integer invoice_id FK
        integer issued_by FK
    }
```

Sales entities are in `sales`; customer, item and employee are in `core`; stock movements and locations are in `inventory`. The diagram shows table cardinalities: a draft can have zero lines; the confirmation rule requires at least one. An order may have several invoices. A stock movement can belong to at most one shipment or to at most one return of its matching movement type.

## Reading the composite foreign keys

| Physical relationship | Foreign key signature | What PostgreSQL ensures |
| --- | --- | --- |
| Invoice line → invoice | `(invoice_id, order_id)` | The invoice line carries that invoice's order. |
| Invoice line → sales order line | `(order_line_id, order_id, item_id)` | The source line belongs to that same order and carries that item. |
| Shipment → sales order line | `(order_line_id, item_id)` | The shipped item matches the item ordered on the line. |
| Shipment / sales return → stock movement | `(movement_id, movement_type, location_id, item_id, quantity)` | The referenced movement matches the type, location, item and quantity. Each document has a non-null, unique movement ID in its own table. |
| Stock movement → stock location | `(location_id)` | The movement references an existing warehouse/location. A shipment or return inherits this guarantee through its composite movement foreign key; the sales documents have no separate direct location foreign key. |
| Credit note → invoice; return → credit note and source line | `(invoice_id, order_id)`; `(credit_note_id, order_id)` and `(order_line_id, order_id, item_id)` | These links keep the credit note and return on the same order and the return on the correct source item. |

For example, an invoice for order 10 cannot accept a line from order 11. Keeping `order_id = 10` fails the foreign key to the source order line; changing it to 11 fails the foreign key to the invoice. The database rejects either mismatch.

Employee roles reference `core.employee(employee_id)`: `sales_order.created_by`, `customer_invoice.issued_by`, `credit_note.issued_by`, and `customer_payment.recorded_by`. These foreign keys identify the employee; authorization remains a separate application rule. This document describes physical tables and constraints, not whether every workflow is enabled on a particular branch.
