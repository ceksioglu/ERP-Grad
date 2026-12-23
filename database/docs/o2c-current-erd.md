# Order to Cash: current physical ERD

This view supplements the [generated sales data dictionary](data-dictionary.md#sales) and follows the installed [sales DDL](../schema/04-sales.sql), [shipment-document migration](../migrations/0005-sales-shipment-document.sql), and [serialized location](../migrations/0009-item-unit-location.sql) and [return](../migrations/0010-item-unit-return.sql) migrations. The generated dictionary is the exhaustive source for columns and constraints. See [the working weekly order report](../reports/o2c/README.md). The standalone [legacy drawing](o2c-er-diagram.svg) shows the first prototype, not the current schema.

```mermaid
erDiagram
    CUSTOMER ||--o{ SALES_ORDER : places
    EMPLOYEE ||--o{ SALES_ORDER : creates
    SALES_ORDER ||--o{ SALES_ORDER_LINE : contains
    ITEM ||--o{ SALES_ORDER_LINE : identifies
    SALES_ORDER_LINE ||--o{ SHIPMENT : ships
    STOCK_MOVEMENT ||--o| SHIPMENT : records
    STOCK_LOCATION ||--o{ STOCK_MOVEMENT : locates
    SALES_ORDER_LINE ||--o{ SHIPMENT_DOCUMENT : prepares
    STOCK_LOCATION ||--o{ SHIPMENT_DOCUMENT : from_location
    EMPLOYEE ||--o{ SHIPMENT_DOCUMENT : creates_or_responsible
    EMPLOYEE |o--o{ SHIPMENT_DOCUMENT : completes
    SHIPMENT |o--o| SHIPMENT_DOCUMENT : completes
    SHIPMENT_DOCUMENT ||--o{ SHIPMENT_DOCUMENT_REASSIGNMENT : records
    EMPLOYEE ||--o{ SHIPMENT_DOCUMENT_REASSIGNMENT : previous_new_or_actor
    SHIPMENT |o--o{ ITEM_UNIT : ships_serial
    ITEM_UNIT ||--o{ ITEM_UNIT_RETURN : returned_unit
    SALES_RETURN ||--o{ ITEM_UNIT_RETURN : contains
    SHIPMENT ||--o{ ITEM_UNIT_RETURN : original_shipment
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
    SHIPMENT {
        integer shipment_id PK
        integer order_line_id FK
        integer movement_id FK
    }
    SHIPMENT_DOCUMENT {
        integer document_id PK
        integer order_id FK
        integer order_line_id FK
        integer item_id FK
        integer location_id FK
        integer shipment_id FK
        integer created_by FK
        integer responsible_employee_id FK
        integer completed_by FK
    }
    SHIPMENT_DOCUMENT_REASSIGNMENT {
        integer reassignment_id PK
        integer document_id FK
        integer previous_employee_id FK
        integer new_employee_id FK
        integer changed_by FK
    }
    ITEM_UNIT {
        integer item_unit_id PK
        integer shipment_id FK
        string serial_number
    }
    ITEM_UNIT_RETURN {
        integer return_id PK, FK
        integer item_unit_id PK, FK
        integer shipment_id FK
        integer item_id FK
    }
    SALES_RETURN {
        integer return_id PK
        integer credit_note_id FK
        integer order_line_id FK
        integer movement_id FK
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

Sales entities are in `sales`; customer, item and employee are in `core`; stock movements and locations are in `inventory`; serialized unit and return-history records are in `production`. Preparing a shipment document does not post stock; the linked shipment appears only on completion. The unique shipment FK permits at most one document per shipment; earlier shipments may have no document. The diagram shows table cardinalities: a draft can have zero lines; the confirmation rule requires at least one. An order may have several invoices. A stock movement can belong to at most one shipment or to at most one return of its matching movement type.

## Reading the composite foreign keys

| Physical relationship | Foreign key signature | What PostgreSQL ensures |
| --- | --- | --- |
| Invoice line → invoice | `(invoice_id, order_id)` | The invoice line carries that invoice's order. |
| Invoice line → sales order line | `(order_line_id, order_id, item_id)` | The source line belongs to that same order and carries that item. |
| Shipment → sales order line | `(order_line_id, item_id)` | The shipped item matches the item ordered on the line. |
| Shipment / sales return → stock movement | `(movement_id, movement_type, location_id, item_id, quantity)` | The referenced movement matches the type, location, item and quantity. Each document has a non-null, unique movement ID in its own table. |
| Stock movement → stock location | `(location_id)` | The movement references an existing warehouse/location. A shipment or return inherits this guarantee through the movement FK; preparation documents independently reference the chosen stock location. |
| Shipment document → order line | `(order_line_id, order_id, item_id)` | The preparation identifies the same source order and item as the line. Its direct `location_id` FK and nullable unique `shipment_id` link the intended location and eventual shipment. |
| Serialized return → source return, unit and shipment | `(return_id, item_id)`, `(item_unit_id, item_id)`, `(shipment_id, item_id)` | All three carry the same item. The composite PK is `(return_id, item_unit_id)`, with uniqueness on `(shipment_id, item_unit_id)`, retaining history even when the unit is back in stock. |
| Credit note → invoice; return → credit note and source line | `(invoice_id, order_id)`; `(credit_note_id, order_id)` and `(order_line_id, order_id, item_id)` | These links keep the credit note and return on the same order and the return on the correct source item. |

For example, an invoice for order 10 cannot accept a line from order 11. Keeping `order_id = 10` fails the foreign key to the source order line; changing it to 11 fails the foreign key to the invoice. The database rejects either mismatch.

Employee roles reference `core.employee(employee_id)`: `sales_order.created_by`, `customer_invoice.issued_by`, `credit_note.issued_by`, and `customer_payment.recorded_by`; shipment document creator, responsible employee and optional completer, plus reassignment previous/new responsible employee and actor, also reference the same master table. These foreign keys identify the employee; authorization remains a separate application rule. This document describes physical tables and constraints, not whether every workflow is enabled on a particular branch.
