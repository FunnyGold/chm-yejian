unit htmlrefs;
{$mode objfpc}{$H+}
interface
function DecodeCharRefs(const S: AnsiString): AnsiString;
implementation
uses SysUtils;
function DecodeCharRefs(const S: AnsiString): AnsiString;
var
  rest, name: AnsiString;
  code: LongInt;
begin
  Result := '';
  if (Length(S) < 3) or (S[1] <> '&') then Exit(S);
  if S[2] = '#' then
  begin
    rest := Copy(S, 3, Length(S) - 3);
    if (rest <> '') and (rest[1] in ['x', 'X']) then
      code := StrToIntDef('$' + Copy(rest, 2, MaxInt), -1)
    else
      code := StrToIntDef(rest, -1);
    if (code > 0) and (code < 256) then
      Result := AnsiChar(code);
    Exit;
  end;
  name := LowerCase(Copy(S, 2, Length(S) - 2));
  if name = 'amp' then Result := '&'
  else if name = 'lt' then Result := '<'
  else if name = 'gt' then Result := '>'
  else if name = 'quot' then Result := '"'
  else if name = 'apos' then Result := ''''
  else if name = 'nbsp' then Result := ' ';
end;
end.