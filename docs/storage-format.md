# Storage format

The on-disk format of the SaveVault store (`SaveVault.Storage`). It is written with milestone M1; until then this page
only states the rules every version of the format follows. The decision behind the store is
[ADR 0002](adr/0002-own-content-defined-chunk-store.md).

- The format has a version number in the store's `config` file; a reader refuses a version it does not know.
- Every file of the store is immutable once written and named after the hash of its content, except `config` and
  the lock file.
- A change of the format is a breaking change: a new format version and, after `1.0.0`, a new major version of the app.
