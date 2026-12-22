# Foundation version-editor integration source

These two unmodified Foundation source assets come from Zoorce revision
`40901d7a78f293095f76c6e97a1f15507c417b75`, under
`src/Zoorce.Web.UI.Foundation/wwwroot/js`. The manifest pins their SHA-256 text
hashes after CRLF-to-LF normalization so checkouts remain portable. The integration
test rejects another body and executes both actual assets with the Krackend
request coordinator and version presenter through a DOM/transport port.

This retained test fixture is not a runtime asset, library publication, installed
package upgrade, real browser or assistive-technology qualification. Production
hosts still require the matched Foundation/Layout source and immutable candidate;
published 1.4.0 does not implement this contract. Refresh these files only for an
explicitly identified new dependency candidate and record its source/hashes.
