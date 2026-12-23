#!/usr/bin/env python3
"""Generates docs/data-dictionary.md and docs/p2m-current-erd.md from an installed database.

Types, keys, links and rules come from PostgreSQL. Only the descriptions are kept here.
It stops with an error if a table or column has no description.

Usage, with the usual PGHOST, PGUSER, ... settings:
    PGDATABASE=erp python3 database/docs/tools/gen_data_dictionary.py
"""
import json
import pathlib
import subprocess

DOCS = pathlib.Path(__file__).resolve().parent.parent
OUT = DOCS / "data-dictionary.md"
P2M_OUT = DOCS / "p2m-current-erd.md"
P2M = ("engineering", "planning", "production")

SCHEMAS = {
    "core": "Master data shared by every business cycle.",
    "inventory": "Stock locations, the shared stock ledger and current balances.",
    "hr": "Hire to Retire: employment periods and status events, department assignments and salaries.",
    "sales": "Order to Cash: orders, shipments, returns, invoices and payments.",
    "engineering": "Plan to Manufacture: recipes and production steps.",
    "planning": "Plan to Manufacture: production plans and material needs.",
    "production": "Plan to Manufacture: production orders, materials and finished goods.",
    "purchasing": "Purchase to Pay: requisitions, orders, receipts, invoices and payments.",
}

TABLES = {
    "core.customer": "A person or company that buys from us.",
    "core.department": "A department of the company.",
    "core.closed_period": "Each time an Admin closed a period. The latest `closed_through` is in force: nothing is posted on or before it (CORE-7).",
    "core.employee": "Who a person is. Job, department and salary are in `hr`.",
    "core.item": "A type of product or material, not one physical piece.",
    "core.item_category": "Item categories.",
    "core.supplier": "A company we buy from.",
    "core.unit_of_measure": "Units that quantities are counted in.",
    "engineering.bom": "Bill of materials (BOM): one revision of an item's recipe.",
    "engineering.bom_line": "One component of a BOM.",
    "engineering.routing": "The steps that make an item.",
    "engineering.routing_operation": "One step of a routing.",
    "engineering.work_center": "A place where production steps are done.",
    "hr.assignment": "An employee's department, position and supervisor over a period.",
    "hr.employment": "One period of employment. A rehire adds a row.",
    "hr.employment_status_event": "Append-only history of successful temporary employment status changes. Existing periods are not backfilled.",
    "hr.position": "Positions employees can hold.",
    "hr.salary": "Salary history. The latest row that has started is the current salary.",
    "inventory.movement_type": "Kinds of stock movement, and whether they add or remove stock.",
    "inventory.stock_balance": "Current stock per location and item. Updated automatically, and read only.",
    "inventory.stock_location": "A store or warehouse.",
    "inventory.stock_movement": "The stock ledger. Every change in stock is one row, and rows never change.",
    "inventory.stock_transfer": "Stock moved between two locations.",
    "planning.material_requirement": "How much of a component a plan line needs.",
    "planning.plan_stock_snapshot": "Stock on hand when the plan was calculated.",
    "planning.production_plan": "A production plan for a period.",
    "planning.production_plan_line": "An item to make in a plan.",
    "production.item_unit": "One physical unit of a serialized item.",
    "production.item_unit_return": "The units each customer return brought back.",
    "production.item_unit_transfer": "The units each stock transfer moved. Reversing the transfer moves them back.",
    "production.material_movement": "Material issued to a production order or returned from it.",
    "production.production_order": "An order to make a quantity of one item.",
    "production.production_order_component": "Material a production order needs.",
    "production.production_order_operation": "A step of a production order.",
    "production.production_receipt": "Finished goods received from a production order.",
    "purchasing.goods_receipt": "One delivery from a supplier against a purchase order, recorded after the goods are inspected. It can't be changed once it is saved.",
    "purchasing.goods_receipt_line": "What arrived for one order line in a delivery: how much passed inspection and went into stock, how much was rejected, and how much has since been billed or sent back.",
    "purchasing.item_supplier": "The supplier price list: which suppliers can sell an item, at what price and how fast. A new order line takes its default price from here.",
    "purchasing.purchase_order": "An order sent to one supplier, in one currency. Goods can only be received against an approved or sent order.",
    "purchasing.purchase_order_line": "One item on a purchase order, with the agreed price and how much of it has arrived so far.",
    "purchasing.purchase_requisition": "An internal request to buy something, raised by a department or created by Manufacturing for a material shortage. It has to be approved before it can be ordered.",
    "purchasing.purchase_requisition_line": "One item and quantity on a requisition.",
    "purchasing.purchase_return": "Accepted goods that we sent back to the supplier. Each return takes the goods out of stock with its own movement.",
    "purchasing.supplier_credit_note": "A credit note from a supplier that lowers what we owe on one of their invoices, for example for returned goods or a price correction.",
    "purchasing.supplier_invoice": "An invoice we received from a supplier for one purchase order. It is paid only after the three-way match (order, receipt, invoice) passes and someone approves it.",
    "purchasing.supplier_invoice_line": "One billed line on a supplier invoice. Each line bills goods from one receipt line, which is what makes the three-way match possible.",
    "purchasing.supplier_payment": "Money we paid to a supplier, or a refund the supplier paid back to us.",
    "purchasing.supplier_payment_allocation": "The part of a payment that settles one invoice. A payment can be split over several invoices of the same supplier.",
    "sales.credit_note": "Lowers what a customer owes on an invoice.",
    "sales.customer_invoice": "An invoice to a customer. An order can have several.",
    "sales.customer_invoice_line": "Shipped goods billed by a customer invoice.",
    "sales.customer_payment": "Money received from a customer or given back.",
    "sales.sales_order": "A customer's order.",
    "sales.sales_order_line": "One item on a sales order.",
    "sales.sales_return": "Goods a customer sent back.",
    "sales.shipment": "One order line shipped from one location.",
    "sales.shipment_document": "A numbered shipment preparation record. Completion links it to the actual shipment and stock posting.",
    "sales.shipment_document_reassignment": "An immutable history entry for a change of the employee responsible for a shipment document.",
}

# Used for a column in any table, unless COLUMNS has a more specific description.
COMMON = {
    "accepted_quantity": "Quantity that passed inspection and entered stock",
    "address": "Street address",
    "allocated_amount": "Total already assigned to invoices",
    "amount": "Amount of money, always positive",
    "approved_by": "Employee who approved it",
    "bank_reference": "Bank's reference for the payment",
    "city": "City",
    "component_item_id": "Item used as a component",
    "contact_person": "Main contact",
    "created_by": "Employee who created it",
    "credit_note_id": "Credit note that covers the return",
    "credited_amount": "Total of its credit notes",
    "currency_code": "Three-letter currency code, such as `TRY`",
    "department_id": "Department",
    "description": "Description",
    "due_on": "Date payment is due",
    "email": "Email address",
    "employment_id": "Employment period",
    "inspected_by": "Employee who inspected the goods",
    "invoice_id": "Invoice",
    "is_active": "Whether it can still be used",
    "issued_by": "Employee who issued it",
    "issued_on": "Date of issue",
    "item_id": "Item",
    "lead_time_days": "Usual number of days to get the item",
    "line_no": "Line number",
    "location_id": "Stock location",
    "movement_id": "Stock movement of these goods",
    "notes": "Notes",
    "order_id": "Order",
    "order_line_id": "Order line",
    "ordered_on": "Order date",
    "paid_amount": "Total paid so far",
    "paid_on": "Payment date",
    "payment_id": "Payment",
    "payment_terms_days": "Days allowed for payment",
    "payment_type": "`PAYMENT` or `REFUND`",
    "phone": "Phone number",
    "planned_finish_date": "Planned finish",
    "planned_start_date": "Planned start",
    "production_order_id": "Production order",
    "production_plan_id": "Production plan",
    "production_plan_line_id": "Plan line",
    "quantity": "Quantity in the item's unit",
    "reason": "Reason",
    "receipt_line_id": "Receipt line",
    "recorded_by": "Employee who recorded it",
    "refunded_amount": "Total refunded so far",
    "reverses_credit_note_id": "Credit note this one cancels",
    "reverses_payment_id": "Payment this one cancels",
    "revision": "Revision label",
    "routing_id": "Routing",
    "subtotal_amount": "Amount before tax",
    "supplier_id": "Supplier",
    "tax_amount": "Tax",
    "tax_number": "Tax number: 10 digits for companies, 11 for individuals",
    "tax_office": "Tax office",
    "tax_rate": "Tax percentage",
    "total_amount": "Amount including tax, calculated automatically",
    "unit_price": "Price per unit, before tax",
    "work_center_id": "Work center",
}

COLUMNS = {
    "core.customer.customer_code": "Customer code",
    "core.customer.customer_name": "Name of the person or company",
    "core.customer.customer_type": "`INDIVIDUAL` or `CORPORATE`",
    "core.customer.created_on": "Date the customer was added",
    "core.department.department_code": "Department code",
    "core.department.department_name": "Department name",
    "core.department.location": "Building",
    "core.department.parent_department_id": "Department it belongs to",
    "core.closed_period.closed_through": "The last closed day",
    "core.closed_period.closed_by": "Admin who closed it",
    "core.closed_period.closed_at": "When it was closed",
    "core.employee.employee_no": "Employee number",
    "core.employee.first_name": "First name",
    "core.employee.last_name": "Last name",
    "core.item.item_code": "Item code",
    "core.item.item_name": "Item name",
    "core.item.category_code": "Category",
    "core.item.unit_code": "Unit the item is counted in",
    "core.item.is_purchasable": "Can be bought",
    "core.item.is_manufacturable": "Can be made",
    "core.item.is_consumable": "Can be used in production",
    "core.item.is_sellable": "Can be sold",
    "core.item.is_serialized": "Each unit has its own serial number",
    "core.item.standard_cost": "Usual cost per unit",
    "core.item.list_price": "Selling price per unit, before tax",
    "core.item.reorder_level": "Order more when stock falls to this level",
    "core.item_category.category_code": "Category code",
    "core.item_category.category_name": "Turkish label",
    "core.supplier.supplier_code": "Supplier code",
    "core.supplier.supplier_name": "Company name",
    "core.unit_of_measure.unit_code": "Unit code",
    "core.unit_of_measure.unit_name": "Turkish label",
    "core.unit_of_measure.allows_fractions": "Whether quantities such as 0.5 make sense",
    "engineering.bom.status": "`DRAFT`, `APPROVED` or `OBSOLETE`",
    "engineering.bom.base_quantity": "Number of units the line quantities make",
    "engineering.bom.effective_from": "First day it can be used",
    "engineering.bom.effective_to": "Last day it can be used. Empty means no end.",
    "engineering.bom_line.bom_id": "BOM",
    "engineering.bom_line.quantity_per": "Quantity needed for the BOM's `base_quantity`",
    "engineering.bom_line.scrap_percent": "Expected waste, added on top",
    "engineering.routing.status": "`DRAFT`, `APPROVED` or `OBSOLETE`",
    "engineering.routing_operation.operation_no": "Order of the step (10, 20, ...)",
    "engineering.routing_operation.operation_name": "Name of the step",
    "engineering.routing_operation.setup_minutes": "Setup time per production order",
    "engineering.routing_operation.run_minutes_per_unit": "Working time per unit",
    "engineering.work_center.work_center_code": "Work center code",
    "engineering.work_center.work_center_name": "Work center name",
    "engineering.work_center.capacity_hours_per_day": "Available hours per day",
    "engineering.work_center.hourly_rate": "Cost per hour",
    "hr.assignment.position_id": "Position",
    "hr.assignment.supervisor_assignment_id": "Supervisor's assignment",
    "hr.assignment.starts_on": "First day",
    "hr.assignment.ends_on": "Last day. Empty while it continues.",
    "hr.employment.employee_id": "Employee",
    "hr.employment.hired_on": "First working day",
    "hr.employment.left_on": "Last working day. Empty while employed.",
    "hr.employment.status": "`ACTIVE`, `ON_LEAVE`, `SUSPENDED`, `TERMINATED` or `RETIRED`",
    "hr.employment.leaving_reason": "`RESIGNED`, `RETIRED`, `TERMINATED` or `OTHER`",
    "hr.employment_status_event.status_event_id": "Generated event identifier",
    "hr.employment_status_event.employment_id": "Employment period affected by the change",
    "hr.employment_status_event.actor_employee_id": "Authenticated employee who recorded the change",
    "hr.employment_status_event.occurred_at": "UTC instant at which the change was recorded",
    "hr.employment_status_event.previous_status": "Prior temporary employment status",
    "hr.employment_status_event.new_status": "Next temporary employment status",
    "hr.position.position_code": "Position code",
    "hr.position.position_title": "Job title",
    "hr.salary.starts_on": "First day of this salary",
    "hr.salary.monthly_salary": "Monthly salary",
    "inventory.movement_type.movement_type": "Movement type code",
    "inventory.movement_type.type_name": "Turkish label",
    "inventory.movement_type.direction": "`1` adds stock, `-1` removes it",
    "inventory.stock_balance.quantity_on_hand": "Current stock",
    "inventory.stock_location.location_code": "Location code",
    "inventory.stock_location.location_name": "Location name",
    "inventory.stock_location.location_type": "`STORE` or `WAREHOUSE`",
    "inventory.stock_movement.movement_type": "Kind of movement",
    "inventory.stock_movement.quantity": "Quantity, always positive. The type decides the direction.",
    "inventory.stock_movement.moved_on": "Date the stock moved",
    "inventory.stock_movement.recorded_at": "When the row was saved",
    "inventory.stock_movement.reason": "Reason. Required for adjustments and reversals.",
    "inventory.stock_movement.reverses_movement_id": "Movement this one cancels",
    "inventory.stock_movement.direction": "1 adds stock, -1 removes it. Filled in from the type. Empty for reversals.",
    "inventory.stock_movement.reverses_direction": "Direction of the movement a reversal cancels. Filled in from the type.",
    "inventory.stock_transfer.from_location_id": "Location the stock left",
    "inventory.stock_transfer.to_location_id": "Location the stock went to",
    "inventory.stock_transfer.out_movement_id": "`TRANSFER_OUT` movement",
    "inventory.stock_transfer.out_type": "Always `TRANSFER_OUT`. Makes sure the out movement has that type.",
    "inventory.stock_transfer.in_movement_id": "`TRANSFER_IN` movement",
    "inventory.stock_transfer.in_type": "Always `TRANSFER_IN`. Makes sure the in movement has that type.",
    "planning.material_requirement.gross_requirement": "Quantity needed, including waste",
    "planning.material_requirement.needed_by_date": "Date it is needed",
    "planning.plan_stock_snapshot.on_hand_quantity": "Total stock at that moment",
    "planning.plan_stock_snapshot.claimed_quantity": "What other approved plans and unfinished production orders still needed of it and hadn't been issued; the plan had the rest (P-4)",
    "planning.production_plan.plan_no": "Plan number",
    "planning.production_plan.plan_name": "Plan name",
    "planning.production_plan.period_start": "First day of the plan",
    "planning.production_plan.period_end": "Last day of the plan",
    "planning.production_plan.status": "`DRAFT`, `APPROVED` or `CLOSED`",
    "planning.production_plan.created_at": "When it was created",
    "planning.production_plan_line.sales_order_line_id": "Customer order line it is for. Empty for stock and parts.",
    "planning.production_plan_line.planned_quantity": "Quantity to make",
    "planning.production_plan_line.assigned_quantity": "Total on production orders that aren't cancelled",
    "production.item_unit.serial_number": "Serial number",
    "production.item_unit.status": "`IN_STOCK`, `SHIPPED` or `SCRAPPED`",
    "production.item_unit.shipment_id": "Shipment it left with",
    "production.item_unit.production_receipt_id": "Receipt it came into stock with. Empty when that wasn't recorded.",
    "production.item_unit.location_id": "Where it is while it's in stock. Empty when nobody has recorded it.",
    "production.item_unit.located_since": "Day it got to that location, or the day the location was recorded",
    "production.item_unit_return.return_id": "Return that brought the unit back",
    "production.item_unit_return.item_unit_id": "Unit that came back",
    "production.item_unit_return.shipment_id": "Shipment the unit had left with",
    "production.item_unit_transfer.transfer_id": "Transfer that moved the unit",
    "production.item_unit_transfer.item_unit_id": "Unit it moved",
    "production.production_order.order_no": "Production order number",
    "production.production_order.bom_id": "BOM used",
    "production.production_order.routing_id": "Routing used",
    "production.production_order.planned_quantity": "Quantity to make",
    "production.production_order.received_quantity": "Finished quantity so far",
    "production.production_order.status": "`PLANNED`, `RELEASED`, `IN_PROGRESS`, `COMPLETED` or `CANCELLED`",
    "production.production_order.actual_start_date": "Actual start",
    "production.production_order.actual_finish_date": "Actual finish",
    "production.production_order.responsible_employee_id": "Employee responsible for the order",
    "production.production_order_component.bom_id": "The order's BOM",
    "production.production_order_component.required_quantity": "Quantity needed",
    "production.production_order_component.issued_quantity": "Quantity issued, minus returns",
    "production.production_order_operation.routing_id": "The order's routing",
    "production.production_order_operation.routing_operation_id": "Routing step",
    "production.production_order_operation.planned_setup_minutes": "Planned setup time",
    "production.production_order_operation.planned_run_minutes": "Planned working time",
    "production.production_order_operation.status": "`WAITING`, `IN_PROGRESS` or `COMPLETED`",
    "production.production_order_operation.operator_id": "Employee doing the step",
    "purchasing.goods_receipt.receipt_no": "Receipt number shown to users, such as `GR-2026-0001`",
    "purchasing.goods_receipt.delivery_note_no": "Number on the supplier's delivery note (irsaliye)",
    "purchasing.goods_receipt.received_on": "Day the goods arrived",
    "purchasing.goods_receipt.received_by": "Employee who took the delivery",
    "purchasing.goods_receipt_line.receipt_id": "The receipt this line belongs to",
    "purchasing.goods_receipt_line.rejected_quantity": "Quantity that failed inspection. It never enters stock",
    "purchasing.goods_receipt_line.rejection_reason": "Why goods were rejected. Required when the rejected quantity is above zero",
    "purchasing.goods_receipt_line.movement_id": "The `RECEIPT` stock movement for the accepted goods. Empty only when nothing was accepted",
    "purchasing.goods_receipt_line.movement_type": "Always `RECEIPT`. Used in the foreign key so the linked movement must be a receipt",
    "production.material_movement.movement_type": "`PROD_ISSUE` (the default) or `PROD_RETURN`. Must match the movement.",
    "purchasing.purchase_return.movement_type": "Always `PURCHASE_RETURN`. Used in the foreign key so the linked movement must be a purchase return",
    "production.production_receipt.movement_type": "Always `PROD_RECEIPT`. Makes sure the movement has that type.",
    "sales.sales_return.movement_type": "Always `SALE_RETURN`. Makes sure the movement has that type.",
    "sales.shipment.movement_type": "Always `SALE_ISSUE`. Makes sure the movement has that type.",
    "sales.shipment_document.prepared_quantity": "Quantity prepared for shipping in the item's unit; no stock movement is posted at preparation.",
    "sales.shipment_document.responsible_employee_id": "Current employee responsible for completing the shipment document.",
    "sales.shipment_document.shipment_id": "Actual shipment posted at completion; empty before completion.",
    "sales.shipment_document.actual_quantity": "Quantity actually shipped; cannot exceed the prepared quantity and is empty before completion.",
    "sales.shipment_document.completed_by": "Employee who completed the document; must match the responsible employee.",
    "sales.shipment_document.completed_on": "Business date when the shipment was completed.",
    "sales.shipment_document_reassignment.document_id": "Shipment document whose responsibility changed.",
    "sales.shipment_document_reassignment.previous_employee_id": "Employee responsible before the change.",
    "sales.shipment_document_reassignment.new_employee_id": "Employee responsible after the change.",
    "sales.shipment_document_reassignment.changed_by": "Employee who recorded the reassignment.",
    "sales.shipment_document_reassignment.changed_at": "When the reassignment was recorded.",
    "purchasing.goods_receipt_line.billed_quantity": "Quantity the supplier has invoiced so far. Can't go above the accepted quantity",
    "purchasing.goods_receipt_line.returned_quantity": "Quantity sent back to the supplier so far. Can't go above the accepted quantity",
    "purchasing.item_supplier.supplier_item_code": "The supplier's own code for the item, as it appears on their documents",
    "purchasing.item_supplier.min_order_quantity": "Smallest quantity the supplier accepts in one order",
    "purchasing.item_supplier.is_preferred": "The first-choice supplier for this item. An item can have only one",
    "purchasing.purchase_order.order_no": "Purchase order number shown to users and sent to the supplier, such as `PO-2026-0001`",
    "purchasing.purchase_order.expected_on": "Day the supplier is expected to deliver",
    "purchasing.purchase_order.status": "`DRAFT`, `APPROVED`, `SENT`, `CLOSED` or `CANCELLED`",
    "purchasing.purchase_order.shipping_address": "Where the supplier should deliver",
    "purchasing.purchase_order_line.requisition_line_id": "Requisition line this order line comes from. Empty when the buyer added the line by hand",
    "purchasing.purchase_order_line.received_quantity": "Quantity accepted on receipts so far. Can't go above the ordered quantity",
    "purchasing.purchase_requisition.requisition_no": "Requisition number shown to users, such as `PR-2026-0001`",
    "purchasing.purchase_requisition.production_plan_id": "Production plan whose material shortage this request covers. Empty for a normal department request",
    "purchasing.purchase_requisition.requested_by": "Employee who made the request",
    "purchasing.purchase_requisition.requested_on": "Day the request was made",
    "purchasing.purchase_requisition.required_by": "Day the goods are needed. Can't be before the request date",
    "purchasing.purchase_requisition.priority": "How urgent it is: `LOW`, `MEDIUM`, `HIGH` or `URGENT`",
    "purchasing.purchase_requisition.status": "`DRAFT`, `SUBMITTED`, `APPROVED`, `REJECTED`, `CLOSED` (turned into an order) or `CANCELLED`",
    "purchasing.purchase_requisition_line.requisition_id": "The requisition this line belongs to",
    "purchasing.purchase_requisition_line.estimated_unit_cost": "Expected price per unit, used for budgeting. The real price is set on the order",
    "purchasing.purchase_return.credit_note_id": "The supplier's credit note for these goods. Empty until it arrives",
    "purchasing.supplier_credit_note.credit_note_no": "The supplier's credit note number",
    "purchasing.supplier_invoice.invoice_no": "The supplier's own invoice number. Unique per supplier",
    "purchasing.supplier_invoice.status": "`RECEIVED`, `APPROVED`, `DISPUTED` or `CANCELLED`. Only approved invoices can be paid",
    "purchasing.supplier_payment.payment_no": "Payment number shown to users",
    "purchasing.supplier_payment.payment_method": "`BANK_TRANSFER`, `EFT`, `CHECK`, `CREDIT_CARD` or `CASH`",
    "sales.credit_note.credit_note_no": "Credit note number",
    "sales.customer_invoice.invoice_no": "Invoice number",
    "sales.customer_invoice.status": "`ISSUED` or `CANCELLED`",
    "sales.customer_payment.payment_no": "Payment number",
    "sales.sales_order.order_no": "Order number",
    "sales.sales_order.customer_id": "Customer",
    "sales.sales_order.status": "`DRAFT`, `CONFIRMED` or `CANCELLED`",
    "sales.sales_order_line.planned_quantity": "Quantity in production plans",
    "sales.sales_order_line.shipped_quantity": "Quantity shipped so far",
    "sales.sales_order_line.returned_quantity": "Quantity the customer sent back",
    "sales.sales_order_line.invoiced_quantity": "Quantity invoiced so far",
    "purchasing.item_supplier.item_id": "The item the supplier sells",
    "purchasing.item_supplier.supplier_id": "The supplier who sells it",
    "purchasing.item_supplier.unit_price": "Agreed price per unit, before VAT",
    "purchasing.item_supplier.currency_code": "Currency of the price, such as `TRY` or `EUR`",
    "purchasing.item_supplier.lead_time_days": "Usual number of days between ordering and delivery",
    "purchasing.purchase_requisition.department_id": "Department that needs the goods",
    "purchasing.purchase_requisition.approved_by": "Employee who approved it. Required once it is approved or closed",
    "purchasing.purchase_requisition.notes": "Free text from the requester",
    "purchasing.purchase_requisition_line.line_no": "Line number within the requisition",
    "purchasing.purchase_requisition_line.item_id": "Item requested",
    "purchasing.purchase_requisition_line.quantity": "Quantity requested, in the item's unit",
    "purchasing.purchase_order.supplier_id": "Supplier the order is placed with",
    "purchasing.purchase_order.ordered_on": "Order date. Goods can't be received before this day",
    "purchasing.purchase_order.payment_terms_days": "Number of days the supplier gives us to pay",
    "purchasing.purchase_order.currency_code": "Currency of the order. Its invoices and payments use the same one",
    "purchasing.purchase_order.created_by": "Buyer who created the order",
    "purchasing.purchase_order.approved_by": "Employee who approved the order. Required for every status except `DRAFT` and `CANCELLED`",
    "purchasing.purchase_order.notes": "Free text for the supplier or the buyer",
    "purchasing.purchase_order_line.order_id": "The order this line belongs to",
    "purchasing.purchase_order_line.line_no": "Line number within the order",
    "purchasing.purchase_order_line.item_id": "Item ordered. Must be the same item as the requisition line, if there is one",
    "purchasing.purchase_order_line.quantity": "Quantity ordered, in the item's unit",
    "purchasing.purchase_order_line.unit_price": "Agreed price per unit, before VAT",
    "purchasing.goods_receipt.order_id": "Purchase order the delivery is for. The supplier comes from this order",
    "purchasing.goods_receipt.location_id": "Warehouse or store where the goods were put",
    "purchasing.goods_receipt.inspected_by": "Employee who inspected the goods. Can be left empty",
    "purchasing.goods_receipt.notes": "Remarks about the delivery",
    "purchasing.goods_receipt_line.line_no": "Line number within the receipt",
    "purchasing.goods_receipt_line.order_id": "Copy of the receipt's order. It lets the database check that the order line belongs to the same order",
    "purchasing.goods_receipt_line.order_line_id": "Order line the goods were delivered for",
    "purchasing.goods_receipt_line.item_id": "Copy of the order line's item, so the stock movement and invoice lines can be checked against it",
    "purchasing.goods_receipt_line.location_id": "Copy of the receipt's location, so the stock movement is checked to go to the same place",
    "purchasing.goods_receipt_line.accepted_quantity": "Quantity that passed inspection and went into stock",
    "purchasing.supplier_invoice.order_id": "Purchase order being billed",
    "purchasing.supplier_invoice.supplier_id": "Copy of the order's supplier. It must match the order",
    "purchasing.supplier_invoice.currency_code": "Copy of the order's currency. It must match the order",
    "purchasing.supplier_invoice.issued_on": "Date on the invoice",
    "purchasing.supplier_invoice.due_on": "Last day to pay. Can't be before the invoice date",
    "purchasing.supplier_invoice.subtotal_amount": "Total of the lines, before VAT",
    "purchasing.supplier_invoice.tax_amount": "VAT on the lines",
    "purchasing.supplier_invoice.total_amount": "Subtotal plus VAT. Calculated by the database",
    "purchasing.supplier_invoice.paid_amount": "Total paid on this invoice so far",
    "purchasing.supplier_invoice.credited_amount": "Total of the supplier's credit notes on this invoice",
    "purchasing.supplier_invoice.refunded_amount": "Overpayments the supplier has paid back. Balance due = total - credited - paid + refunded",
    "purchasing.supplier_invoice.recorded_by": "Employee who entered the invoice",
    "purchasing.supplier_invoice.approved_by": "Employee who approved it after the three-way match. Required before any payment",
    "purchasing.supplier_invoice_line.invoice_id": "The invoice this line belongs to",
    "purchasing.supplier_invoice_line.line_no": "Line number within the invoice",
    "purchasing.supplier_invoice_line.order_id": "Copy of the invoice's order, so the receipt line is checked to be from the same order",
    "purchasing.supplier_invoice_line.receipt_line_id": "Receipt line being billed",
    "purchasing.supplier_invoice_line.item_id": "Copy of the receipt line's item",
    "purchasing.supplier_invoice_line.quantity": "Quantity billed. The total billed on a receipt line can't exceed what was accepted",
    "purchasing.supplier_invoice_line.unit_price": "Price per unit on the invoice, before VAT. Compared with the order price in the three-way match",
    "purchasing.supplier_invoice_line.tax_rate": "VAT rate in percent, such as `20`",
    "purchasing.supplier_credit_note.invoice_id": "Invoice the credit note reduces",
    "purchasing.supplier_credit_note.order_id": "Copy of the invoice's order, so returns can only be linked to a credit note of the same order",
    "purchasing.supplier_credit_note.issued_on": "Date on the credit note",
    "purchasing.supplier_credit_note.reason": "Why the supplier gave the credit, such as returned goods or a price difference",
    "purchasing.supplier_credit_note.subtotal_amount": "Credited amount before VAT",
    "purchasing.supplier_credit_note.tax_amount": "VAT on the credited amount",
    "purchasing.supplier_credit_note.recorded_by": "Employee who entered the credit note",
    "purchasing.supplier_credit_note.reverses_credit_note_id": "Set only on a reversal: the credit note it cancels, for the same invoice and amounts",
    "purchasing.purchase_return.order_id": "Copy of the receipt line's order",
    "purchasing.purchase_return.receipt_line_id": "Receipt line the goods came from. Only accepted goods can be returned",
    "purchasing.purchase_return.item_id": "Copy of the receipt line's item",
    "purchasing.purchase_return.location_id": "Location the goods leave from",
    "purchasing.purchase_return.quantity": "Quantity sent back, in the item's unit",
    "purchasing.purchase_return.movement_id": "The `PURCHASE_RETURN` stock movement that takes the goods out of stock",
    "purchasing.purchase_return.reason": "Why the goods were sent back",
    "purchasing.supplier_payment.supplier_id": "Supplier who was paid, or who paid us back",
    "purchasing.supplier_payment.payment_type": "`PAYMENT` (money we paid) or `REFUND` (money the supplier paid back)",
    "purchasing.supplier_payment.paid_on": "Day the money moved",
    "purchasing.supplier_payment.bank_reference": "Reference number from the bank, if there is one",
    "purchasing.supplier_payment.currency_code": "Currency of the payment. Only invoices in the same currency can be settled with it",
    "purchasing.supplier_payment.amount": "Amount of the payment, always positive",
    "purchasing.supplier_payment.allocated_amount": "Part of the amount already assigned to invoices",
    "purchasing.supplier_payment.recorded_by": "Employee who entered the payment",
    "purchasing.supplier_payment.reverses_payment_id": "Set only on a reversal: the payment it cancels. A payment can be reversed once",
    "purchasing.supplier_payment_allocation.payment_id": "Payment being split",
    "purchasing.supplier_payment_allocation.invoice_id": "Invoice this part settles",
    "purchasing.supplier_payment_allocation.supplier_id": "Copy of the supplier, so payment and invoice must belong to the same supplier",
    "purchasing.supplier_payment_allocation.currency_code": "Copy of the currency, so payment and invoice must be in the same currency",
    "purchasing.supplier_payment_allocation.amount": "Amount of the payment that goes to this invoice",
}

QUERY = """
SELECT json_agg(t ORDER BY t.name COLLATE "C") FROM (  -- the same order whatever the database's locale
    SELECT c.oid::regclass::text AS name,
        (SELECT json_agg(json_build_object('name', attname, 'type', format_type(atttypid, atttypmod), 'required', attnotnull,
                'identity', attidentity <> '') ORDER BY attnum)
         FROM pg_attribute WHERE attrelid = c.oid AND attnum > 0 AND NOT attisdropped) AS columns,
        (SELECT json_agg(json_build_object('name', conname, 'kind', contype, 'rule', pg_get_constraintdef(k.oid), 'target', confrelid::regclass::text,
                'columns', (SELECT json_agg(attname ORDER BY ord) FROM unnest(conkey) WITH ORDINALITY u(num, ord)
                            JOIN pg_attribute ON attrelid = conrelid AND attnum = num)) ORDER BY conname)
         FROM pg_constraint k WHERE conrelid = c.oid AND contype IN ('p', 'f', 'u', 'c', 'x')) AS constraints
    FROM pg_class c JOIN pg_namespace n ON n.oid = relnamespace
    WHERE relkind = 'r' AND nspname = ANY ('{%s}')) t
""" % ",".join(SCHEMAS)


def keys(table, kind):
    return [c for c in table["constraints"] if c["kind"] == kind]


def diagram(tables, others=()):
    """Mermaid diagram of the tables and their links, and the links other tables have to them. Links to core.employee are left out."""
    lines = ["```mermaid", "erDiagram"]
    for t in tables:
        primary = {c for k in keys(t, "p") for c in k["columns"]}
        foreign = {k["columns"][0] for k in keys(t, "f")}
        lines.append(f"    {t['name'].split('.')[1]} {{")
        for c in t["columns"]:
            marks = [m for m, group in (("PK", primary), ("FK", foreign)) if c["name"] in group]
            if marks:
                lines.append(f"        {c['type'].split('(')[0].replace('character varying', 'varchar')} {c['name']} {', '.join(marks)}")
        lines.append("    }")
    own = {t["name"] for t in tables}
    for t in [*tables, *others]:
        optional = {c["name"] for c in t["columns"] if not c["required"]}
        unique = [k["columns"] for k in keys(t, "u") + keys(t, "p")]
        targets = {k["target"] for k in keys(t, "f")} - {"core.employee"}
        for target in sorted(targets if t["name"] in own else targets & own):
            links = [k for k in keys(t, "f") if k["target"] == target]
            parent = "|o" if all(set(k["columns"]) & optional for k in links) else "||"
            child = "o|" if all(k["columns"][:1] in unique for k in links) else "o{"
            lines.append(f"    {target.split('.')[1]} {parent}--{child} {t['name'].split('.')[1]} : \"\"")
    return lines + ["```", ""]


def p2m_erd(tables):
    """All of Plan to Manufacture in one diagram: its three schemas, and the other cycles' tables linked to or from them."""
    own = [t for schema in P2M for t in tables if t["name"].startswith(schema + ".")]
    names = {t["name"] for t in own}
    incoming = [t for t in tables if t["name"] not in names and names & {k["target"] for k in keys(t, "f")}]
    shared = sorted({k["target"] for t in own for k in keys(t, "f")} - names | {t["name"] for t in incoming})

    def listed(name):
        return f"| [`{name}`](data-dictionary.md#{name.replace('.', '')}) | {TABLES[name]} |"

    return ["# Plan to Manufacture: current physical ERD", "",
            "Generated by `tools/gen_data_dictionary.py` from the database, with the [data dictionary](data-dictionary.md), "
            "which describes every column and rule. The older drawings (`p2m-er-diagram.svg`, `p2m-logical-model.svg`, "
            "`p2m-process-flow.svg`) show the first prototype, not this schema.", "",
            "Each box lists a table's keys. A forked line end means that many rows there can belong to one row at the other end. "
            "Links to `core.employee` (who approved, received, operated ...) are left out to keep the diagram readable.", "",
            *diagram(own, incoming),
            "## Plan to Manufacture tables", "", "| Table | What it holds |", "| --- | --- |", *map(listed, sorted(names)), "",
            "## Tables of the other cycles it's linked with", "",
            "`purchasing.purchase_requisition` links to the production plan whose shortages it covers: approving a plan creates it (MFG-23).", "",
            "| Table | What it holds |", "| --- | --- |", *map(listed, shared)]


def main():
    result = subprocess.run(["psql", "-X", "-At", "-c", QUERY], capture_output=True, text=True, check=True)
    # PostgreSQL quotes names that are also keywords, such as "position"
    tables = json.loads(result.stdout.replace('\\"', ''))
    missing = [t["name"] for t in tables if t["name"] not in TABLES]
    out = ["# Data Dictionary", "",
           "Generated by `tools/gen_data_dictionary.py`. Edit the descriptions there, not here.", "",
           "All of Plan to Manufacture in one diagram: [p2m-current-erd.md](p2m-current-erd.md).", "",
           "PK is the primary key and FK links to another table. "
           "The rules under each table carry the names PostgreSQL reports when one is broken.", ""]
    for schema, about in SCHEMAS.items():
        group = [t for t in tables if t["name"].startswith(schema + ".")]
        out += [f"## `{schema}`", "", about, ""] + diagram(group)
        for t in group:
            out += [f"### `{t['name']}`", "", TABLES.get(t["name"], ""), "",
                    "| Column | Type | Required | Key | Meaning |", "| --- | --- | --- | --- | --- |"]
            primary = {c for k in keys(t, "p") for c in k["columns"]}
            for c in t["columns"]:
                name = f"{t['name']}.{c['name']}"
                meaning = "Generated identifier" if c["identity"] else COLUMNS.get(name) or COMMON.get(c["name"])
                if not meaning:
                    missing.append(name)
                links = sorted({k["target"] for k in keys(t, "f") if k["columns"][0] == c["name"]})
                key = ["PK"] * (c["name"] in primary) + [f"FK → `{x}`" for x in links]
                out.append(f"| `{c['name']}` | `{c['type']}` | {'Yes' if c['required'] else ''} | {', '.join(key)} | {meaning} |")
            rules = keys(t, "c") + keys(t, "u") + keys(t, "x")
            if rules:
                out += ["", "Rules:", ""] + [f"- `{k['name']}`: `{k['rule']}`" for k in rules]
            out.append("")
    unused = [k for k in COLUMNS if k.rsplit(".", 1)[0] not in {t["name"] for t in tables}
              or k.rsplit(".", 1)[1] not in {c["name"] for t in tables if t["name"] == k.rsplit(".", 1)[0] for c in t["columns"]}]
    if missing or unused:
        raise SystemExit(f"No description: {missing}\nNo such column: {unused}")
    OUT.write_text("\n".join(out).rstrip() + "\n", encoding="utf-8")
    P2M_OUT.write_text("\n".join(p2m_erd(tables)).rstrip() + "\n", encoding="utf-8")
    print(f"{OUT.name}: {len(tables)} tables, {sum(len(t['columns']) for t in tables)} columns; {P2M_OUT.name}")


if __name__ == "__main__":
    main()
