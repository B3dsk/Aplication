PRAGMA foreign_keys=ON;
CREATE TABLE department(id INTEGER PRIMARY KEY,name TEXT NOT NULL,normalized_name TEXT NOT NULL UNIQUE);
CREATE TABLE instrument(
 id INTEGER PRIMARY KEY,asset_id TEXT NOT NULL UNIQUE,serial TEXT,serial_key TEXT UNIQUE,
 name TEXT NOT NULL,manufacturer TEXT NOT NULL,model TEXT,department_id INTEGER NOT NULL REFERENCES department(id),
 measurement_range TEXT,purpose TEXT,responsible_person TEXT,category TEXT,
 usage_state TEXT CHECK(usage_state IN ('active','stored')),
 calibration_mode TEXT CHECK(calibration_mode IN ('internal','external','none')),
 last_calibration TEXT,interval_months INTEGER CHECK(interval_months>0),
 operational_check_months INTEGER CHECK(operational_check_months>0),
 intermediate_check_months INTEGER CHECK(intermediate_check_months>0),
 metrological_state TEXT NOT NULL CHECK(metrological_state IN ('valid','invalid','restricted','failed','in_calibration','retired','unreviewed')),
 source_result TEXT,certificate_number TEXT,label_present TEXT,label_type TEXT,notes TEXT,line TEXT,station TEXT,tool_id TEXT,
 needs_review INTEGER NOT NULL DEFAULT 1 CHECK(needs_review IN (0,1)),source_row INTEGER NOT NULL
);
CREATE TABLE calibration(id INTEGER PRIMARY KEY,instrument_id INTEGER NOT NULL REFERENCES instrument(id),
 calibration_date TEXT NOT NULL,performer TEXT,result TEXT,certificate_number TEXT,source TEXT NOT NULL);
CREATE TABLE receipt(id INTEGER PRIMARY KEY,receipt_number TEXT NOT NULL UNIQUE,received_on TEXT NOT NULL,
 department_id INTEGER NOT NULL REFERENCES department(id),handed_by TEXT,instrument_name TEXT,quantity INTEGER NOT NULL CHECK(quantity>0),
 manufacturer_type TEXT,requested_action TEXT,intake_condition TEXT,damage_notes TEXT,label_due_date TEXT,
 received_by TEXT,workflow_state TEXT,released_on TEXT,returned_to TEXT,notes TEXT,source_row INTEGER NOT NULL);
CREATE TABLE receipt_instrument(receipt_id INTEGER NOT NULL REFERENCES receipt(id),
 instrument_id INTEGER NOT NULL REFERENCES instrument(id),PRIMARY KEY(receipt_id,instrument_id));
CREATE TABLE audit_log(id INTEGER PRIMARY KEY,occurred_at TEXT NOT NULL,actor TEXT NOT NULL,
 entity_type TEXT NOT NULL,entity_key TEXT NOT NULL,action TEXT NOT NULL,old_value TEXT,new_value TEXT);
CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit_log BEGIN SELECT RAISE(ABORT,'Audit log is append-only'); END;
CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit_log BEGIN SELECT RAISE(ABORT,'Audit log is append-only'); END;
PRAGMA user_version=1;
