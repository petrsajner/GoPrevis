# GoPrevis private Python runtime

The Windows installer carries a private x64 CPython distribution, the pinned Windows NumPy and Pillow wheels, the offline setup script and a health check. The bundled PSF distribution includes `venv`, its Windows launchers, Microsoft runtime DLLs and the local `ensurepip` bootstrap. NumPy's wheel includes the matching OpenBLAS library. The original package licenses are distributed with the payload. The `goprevis` SDK from `tools/sdk` is copied to `sdk` beside the environment, which finds it through `goprevis-sdk.pth`; its digest in the payload's `runtime.json` makes Setup renew the environment when the SDK changes.

## Build and verify

Run the following from the repository root on the build workstation. The builder uses the Python standard library. Initial packaging downloads the exact artifacts in `runtime.json` and verifies their SHA-256 digests. Later builds can use the verified local downloads in `.tools/python-runtime-cache`. The installer takes `build/python-runtime-windows-x64` as its offline payload.

```powershell
python tools/python-runtime/build_runtime.py
python tools/python-runtime/build_runtime.py --verify-only
```

`--output` selects another payload directory. The inventory records every payload file so the verification step can detect modifications and extra files, including a mistakenly pre-created venv.

## Provision at the final destination

After extraction to the installation's `tools/python` directory, Setup invokes the bundled interpreter. The following commands show the same operation in PowerShell, with the current directory set to that runtime directory.

```powershell
& .\base\python.exe -I -B .\manage_runtime.py install
& .\venv\Scripts\python.exe -I -B .\check_runtime.py
```

The manager creates a genuine virtual environment at its final path and installs from the local wheel files. A healthy installation passes through immediately. Replacement preserves the previous private environment during provisioning and restores it if the new environment fails validation. GoPrevis and its agents can run the resulting executable directly using its absolute path.

The health check prints one JSON object. Exit code zero means the interpreter, base, package locations, versions, linear algebra and PNG roundtrip all match this installation. Exit code one reports a failed check. Installation also uses zero for success and one for failure.

## Artifact provenance

The PSF's NuGet catalog publishes the SHA-512 of the complete signed CPython package. For version 3.14.10 it is `7d9967d913d899f64ba1511854d69ccd009ab64b99c8b1d2ba184c863ce682d1d214ffa694286ac95a559a3af95a2da8e994375b02be074bde7eacfd902a5371`. The artifact was cross-checked against that digest before recording its SHA-256 in the lock. Both wheel digests come from PyPI release metadata. [PSF Python distribution on NuGet](https://docs.python.org/3.14/using/windows.html#the-nuget-org-packages) · [CPython catalog record](https://api.nuget.org/v3/catalog0/data/2026.10.26.04.37.43/python.3.14.10.json) · [NumPy 2.5.5](https://pypi.org/pypi/numpy/2.5.5/json) · [Pillow 13.0.0](https://pypi.org/pypi/pillow/13.0.0/json)
