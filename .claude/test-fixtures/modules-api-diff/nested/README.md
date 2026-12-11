# nested

The public nested type `Inner` of the unmarked public type `Acme.Sprocket` loses its public method `Reset`.

Expected candidates: exactly one `member-removed` whose type is `Acme.Sprocket+Inner`, reported at the declaration in the base file (line 11).

```json
{"kind":"member-removed","type":"Acme.Sprocket+Inner","member":"method Reset()","before":"public void Reset()","after":null,"base":{"path":"src/Acme/Sprocket.cs","line":11},"head":null,"conditions":null}
```
