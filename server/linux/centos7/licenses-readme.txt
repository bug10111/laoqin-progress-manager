Private Linux runtime libraries and dynamic loader

The x86-64 ELF files in the parent directory were extracted from the AlmaLinux 8
BaseOS RPMs listed in sources.tsv. The binary RPM SHA-256 values were checked
against AlmaLinux repository metadata. The corresponding exact source RPMs are
available through the AlmaLinux Vault URLs listed in the same file.

The loader ld.so is a byte-for-byte copy of ld-linux-x86-64.so.2. The other
library files are stored under their ELF SONAMEs. The distribution's license
notices are in the package subdirectories. The GCC runtime library licenses
and the GCC Runtime Library Exception in libgcc/ also cover libstdc++, which
was built from the same exact gcc source RPM.
