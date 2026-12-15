# Baixar Notas Fiscais

Programa para Windows (e Mac, em teste) que baixa as notas fiscais (NF-e) recebidas pelo CNPJ da empresa, direto da SEFAZ, e salva o XML e o PDF (DANFE) numa pasta organizada por ano e mês. Ninguém precisa digitar chave de acesso.

## Download

**[⬇ Baixar BaixaNotas.exe](https://github.com/marcellphelipe/baixa-notas/raw/main/BaixaNotas.exe)** (Windows 10/11, 64 bits, ~80 MB, não precisa instalar nada antes)

Se o Windows mostrar "O Windows protegeu o computador", clique em **Mais informações** e depois em **Executar assim mesmo**. O aviso aparece porque o programa não é assinado digitalmente.

### Mac (em teste)

- [⬇ Mac com Apple Silicon (M1, M2, M3, M4…)](https://github.com/marcellphelipe/baixa-notas/raw/main/BaixaNotas-Mac-AppleSilicon.zip)
- [⬇ Mac com processador Intel](https://github.com/marcellphelipe/baixa-notas/raw/main/BaixaNotas-Mac-Intel.zip)

Descompacte o arquivo, mova o `BaixaNotas.app` para a pasta **Aplicativos** e, como o app não é assinado pela Apple, rode uma vez no Terminal:

```
xattr -dr com.apple.quarantine /Applications/BaixaNotas.app
codesign --force --deep -s - /Applications/BaixaNotas.app
```

No Mac, a senha do certificado fica guardada no app Chaves (Keychain). 

## O que o programa baixa

- **Baixa:** NF-e (nota fiscal eletrônica de produtos, modelo 55) que fornecedores emitiram para o CNPJ da empresa, dos últimos 90 dias (é o prazo que a SEFAZ guarda).
- **Não baixa:** notas de serviço (NFS-e, da prefeitura), cupons fiscais (NFC-e), conhecimentos de transporte (CT-e) nem as notas que a própria empresa emite.

## Feito para computadores modestos

- Só abre quando a pessoa clica no atalho; não abre sozinho quando o computador liga. Versões antigas que abriam sozinhas são desfeitas ao abrir esta.
- Faz uma busca e termina; não fica horas aberto esperando a SEFAZ. As notas que a SEFAZ ainda não liberou vêm na próxima vez que abrir.
- Roda com prioridade baixa, para não atrapalhar os outros programas, e devolve a memória ao Windows ao terminar.
- Só lê as pastas dos meses que interessam, em vez de varrer todas as notas de todos os anos no Google Drive.

## Primeira vez

1. Abra o `BaixaNotas.exe`. A tela de configuração aparece.
2. **Certificado digital:** escolha o arquivo `.pfx` em "Procurar...", digite a senha e clique em **Verificar certificado**. Também dá para usar um certificado instalado no Windows ou um token A3.
3. **Simular (testar sem baixar):** consulta a SEFAZ e lista as notas disponíveis. Não registra nada na SEFAZ e não salva arquivos.
4. **Pasta:** escolha onde salvar as notas (por exemplo, uma pasta do Google Drive).
5. **Salvar:** o programa se instala sozinho, cria o atalho "Baixar Notas Fiscais" na Área de Trabalho e no menu Iniciar.
6. Clique em **Buscar notas agora**.

As notas ficam assim:

```
NOTAS FISCAIS\2026\11 - NF NOVEMBRO 26\2026-11-30 - NF 289877 - FORNECEDOR.xml
NOTAS FISCAIS\2026\11 - NF NOVEMBRO 26\2026-11-30 - NF 289877 - FORNECEDOR.pdf
```

Se a pasta do ano ou do mês já existir, ela é reconhecida pelo número no início do nome (ex.: `06 - NG JUNHO 26`) e usada como está. Só quando não existe é que o programa cria uma nova nesse padrão.

## Como funciona

- Usa o serviço oficial **Distribuição de DF-e** do Ambiente Nacional da NF-e, autenticado com o certificado da empresa.
- Para cada nota nova, registra a **Ciência da Operação** (evento 210210), que libera o XML completo. A ciência só informa que a empresa sabe da nota; não confirma nem recusa a operação.
- Respeita a regra da SEFAZ de esperar 1 hora entre consultas quando não há novidades. Nos dias com notas novas, a janela pode ficar aberta até cerca de 1 hora esperando a liberação.
- Avisa quando um fornecedor cancela uma nota.
- A SEFAZ guarda as notas nesse serviço por cerca de 3 meses.

Configuração, estado e registros ficam em `%LOCALAPPDATA%\BaixaNotas` (pasta `logs` para diagnóstico).

## Notas que já estão na pasta

Antes de buscar, o programa olha a pasta escolhida, incluindo as subpastas, e reconhece as notas que já estão lá pela chave de acesso. A chave pode estar no nome do arquivo (como o consultadanfe salva) ou dentro do XML.

- Se a nota já tem XML e PDF, ela não é baixada de novo e nem recebe ciência.
- Se tem só o XML, o PDF é gerado ao lado.
- Se tem só o PDF, o XML é salvo ao lado, com o mesmo nome.

## Atualizar

Feche o programa se estiver aberto, baixe a versão nova e abra. Ela substitui a cópia instalada sozinha.

## Desenvolvimento

- `src/Core`: lógica (SEFAZ, assinatura, DANFE, simulação). `net8.0`, testável em qualquer sistema.
- `src/App`: janelas em [Avalonia](https://avaloniaui.net/) (`net8.0`); dá para renderizar as telas fora do Windows, com o Avalonia.Headless.
- `testes`: testes automatizados (`dotnet test testes`).

Gerar o executável:

```
dotnet publish src/App -c Release -r win-x64 -o publicar
```

O PDF usa o [QuestPDF](https://www.questpdf.com/) (licença Community, gratuita para empresas com faturamento anual abaixo de US$ 1 milhão).
