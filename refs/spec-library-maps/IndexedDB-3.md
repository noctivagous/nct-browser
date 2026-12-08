# Section map - Indexed Database API 3.0 (IndexedDB-3)

Living text: https://w3c.github.io/IndexedDB/
Stored source: index.bs

Section outline (top levels, from the stored source):

- Introduction #
- Constructs #
  - Database ##
    - Database connection ###
  - Object store ##
    - Object store handle ###
  - Values ##
  - Keys ##
  - Key path ##
  - Index ##
    - Index handle ###
  - Transactions ##
    - Transaction lifecycle ###
    - Transaction scheduling ###
    - Upgrade transactions ###
  - Requests ##
    - Open requests ###
    - Connection queues ###
  - Key range ##
  - Cursor ##
  - Key generators ##
  - Record snapshot ##
- Exceptions #
- API #
  - The {{IDBRequest}} interface ##
  - Event interfaces ##
  - The {{IDBFactory}} interface ##
  - The {{IDBDatabase}} interface ##
  - The {{IDBObjectStore}} interface ##
  - The {{IDBIndex}} interface ##
  - The {{IDBKeyRange}} interface ##
  - The {{IDBRecord}} interface ##
  - The {{IDBCursor}} interface ##
  - The {{IDBTransaction}} interface ##
- Algorithms #
  - Opening a database connection ##
  - Closing a database connection ##
  - Deleting a database ##
  - Committing a transaction ##
  - Aborting a transaction ##
  - Asynchronously executing a [=/request=] ##
  - Upgrading a database ##
  - Aborting an upgrade transaction ##
  - Firing a success event ##
  - Firing an error event ##
  - Clone a value ##
  - Creating a request to retrieve multiple items ##
- Database operations #
  - Object store storage operation ##
  - Object store retrieval operations ##
  - Index retrieval operations ##
  - Object store deletion operation ##
  - Record counting operation ##
  - Object store clear operation ##
  - Cursor iteration operation ##
- ECMAScript binding #
  - Extract a key from a value ##
  - Inject a key into a value ##
  - Convert a key to a value ##
  - Convert a value to a key ##
- Privacy considerations #
  - User tracking ##
  - Cookie resurrection ##
  - Sensitivity of data ##
- Security considerations #
  - DNS spoofing attacks ##
  - Cross-directory attacks ##
  - Implementation risks ##
  - Persistence risks ##
- Accessibility considerations #
- Revision history #
- Acknowledgements #

Full headings data: webref/curated/headings/ in this library.
