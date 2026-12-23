# CafeDebug API

<a href="README.md"><img src="https://flagcdn.com/w20/br.png" alt="Brasil" width="20" style="vertical-align: middle;" /> Português</a> | <a href="README.en-US.md"><img src="https://flagcdn.com/w20/us.png" alt="United States" width="20" style="vertical-align: middle;" /> English</a>

![image](https://user-images.githubusercontent.com/11943572/234849730-c6b41618-6c13-4a87-9b5e-5b9d16ba4474.png)

<p align="center">
  <img src="https://img.shields.io/badge/Framework-dotnet-blue"/> 
  <img src="https://img.shields.io/badge/Framework%20version-dotnet%2010-blue"/>
  <img src="https://img.shields.io/badge/Language-C%23-blue"/> 
  <img src="https://img.shields.io/badge/Status-development-green"/>
</p>

<p align="center">
  <a href="https://github.com/JessicaNathany/cafedebug-backend.api/actions/workflows/ci-cd.yml">
    <img src="https://github.com/JessicaNathany/cafedebug-backend.api/actions/workflows/ci-cd.yml/badge.svg?branch=main" alt="CI/CD Pipeline Status"/>
  </a>
  <a href="https://github.com/JessicaNathany/cafedebug-backend.api/releases">
    <img src="https://img.shields.io/github/v/release/JessicaNathany/cafedebug-backend.api?display_name=tag" alt="Latest Release"/>
  </a>
  <a href="https://github.com/JessicaNathany/cafedebug-backend.api/pkgs/container/cafedebug-backend.api">
    <img src="https://img.shields.io/badge/registry-GHCR-blue" alt="GitHub Container Registry"/>
  </a>
</p>

## Sobre o projeto 📑

Este é o repositório do projeto API Café Debug. Essa API tem como objetivo manter o backend separado do frontend<br/>
trazendo informações do podcast como episódios e agenda e outros conteúdos relacionado a tecnologia.<br />
[site café debug](https://www.cafedebug.com.br) atual.

## Tecnologias

Este projeto utiliza as seguintes tecnologias principais:

- .NET 10 (C#) — plataforma do backend
- Entity Framework Core — ORM para acesso ao MySQL
- MySQL — banco de dados relacional
- Docker / docker-compose — facilitação do ambiente local
- xUnit / Moq — framework de testes unitários e mocking

## Requisitos 📋

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [MySQL](https://www.mysql.com/)
- [Docker](https://www.docker.com/)


## Setup 🔧

### 1. Clonar ou fazer fork do repositório
Você pode clonar o repositório diretamente ou criar um fork no GitHub e clonar seu fork. Exemplo:

```bash
git clone https://github.com/JessicaNathany/cafedebug-backend.api.git
cd cafedebug-backend.api
```

### 2. Configure o banco de dados

Para rodar a base local, faça um [clone deste projeto](https://github.com/JessicaNathany/debug-automation) e execute os comandos abaixo:

Dê permissão ao arquivo .sh:
```bash
chmod +x run.sh
```

Execute o script do banco de dados:
```bash
./run.sh -up
```

### 3. Configure o appsettings

Copie o arquivo de template:
```bash
cp appsettings.json appsettings.Development.json
```

Edite o arquivo `appsettings.Development.json` e substitua os placeholders:
```json
{
  "ConnectionStrings": {
    "CafedebugConnectionStringMySQL": "Server=localhost;Port=3306;Database=cafedebug;User=root;Password=sua-senha;"
  },
  "JwtSettings": {
    "Issuer": "https://api.cafedebug.com.br",
    "Audience": "https://cafedebug.com.br",
    "SigningKey": "sua-chave-secreta-minimo-32-caracteres-aqui",
    "ValidForMinutes": 15,
    "RefreshTokenValidForMinutes": 10080
  },
  "HealthChecksUI": {
    "HealthChecks": [
      {
        "Name": "Cafe Debug API Health",
        "Uri": "http://localhost:5000/health"
      }
    ]
  },
  "Storage": {
    "AWS": {
      "S3": {
        "Bucket": "cafedebug-images",
        "ServiceUrl": "http://localhost:9000",
        "BaseUrl": "http://localhost:9000/cafedebug-images",
        "Region": null,
        "ForcePathStyle": true,
        "UseHttp": true
      }
    }
  }
}
```

**⚠️ IMPORTANTE:** Nunca commite o arquivo `appsettings.Development.json` com dados reais!

#### Valores necessários:

| Placeholder                         | Descrição                                                                                | Exemplo                                                                   |
|-------------------------------------|------------------------------------------------------------------------------------------|---------------------------------------------------------------------------|
| `{connection-string}`               | String de conexão MySQL                                                                  | `Server=localhost;Port=3306;Database=cafedebug;User=root;Password=senha;` |
| `{issuer}`                          | Emissor do token JWT                                                                     | `https://api.cafedebug.com.br`                                            |
| `{audience}`                        | Audiência do token JWT                                                                   | `https://cafedebug.com.br`                                                |
| `{signing-key}`                     | Chave secreta para assinar tokens (mínimo 32 caracteres)                                 | Use uma string aleatória forte                                            |
| `{valid-for-minutes}`               | Tempo de validade do access token em minutos                                             | `15`                                                                      |
| `{refresh-token-valid-for-minutes}` | Tempo de validade do refresh token em minutos                                            | `10080` (7 dias)                                                          |
| `{health-check-uri}`                | URI do health check                                                                      | `http://localhost:5000/health`                                            |
| `{bucket}`                          | Nome do bucket do S3                                                                     | `cafedebug-images`                                                        |
| `{s3-url}`                          | URL pública base. Em AWS, inclua o bucket; em MinIO, use o endpoint e o bucket           | `https://{bucket}.s3.{region}.amazonaws.com` ou `http://localhost:9000/{bucket}` |
| `{region}`                          | Região do serviço AWS (se aplicável). MinIO usar sempre `null`                           | `us-east-1` ou `null`                                                     |
| `{force-path-style}`                | Se `true`, acessa o bucket como caminho da URL (`host/bucket`). MinIO usar sempre `true` | `true` ou `false`                                                         |
| `{use-http}`                        | Se `true`, usa HTTP ao invés de HTTPS. MinIO usar sempre `true`                          | `true` ou `false`                                                         |
| `{service-url}`                     | Url do serviço do MinIO.                                                                 | `http://localhost:9000`                                                   |


### 4. Restaure as dependências
```bash
dotnet restore
```

### 5. Execute o projeto
```bash
dotnet run --project src/cafedebug-backend.api
```

A API estará disponível em: `http://localhost:5000` ou `https://localhost:5001`

## Tests 🧪

Execute `dotnet test` com o Docker iniciado para que o Testcontainers crie o banco de integração. Consulte o [guia de contribuição](docs/CONTRIBUTING.md#running-the-tests) para executar apenas os testes que dispensam Docker e entender a organização da suíte.

## Endpoints :clipboard: <br/>
Admin - Episódios

- `GET /api/v1/admin/episodes` — lista episódios
- `GET /api/v1/admin/episodes/{id}` — obtém episódio por id
- `POST /api/v1/admin/episodes` — cria episódio (Authorize)
- `PUT /api/v1/admin/episodes/{id}` — atualiza episódio (Authorize)
- `DELETE /api/v1/admin/episodes/{id}` — remove episódio (Authorize)
- `PATCH /api/v1/admin/episodes/{id}` — atualiza parcialmente um episódio (Authorize)

### Arquitetura

<img width="1154" height="614" alt="image" src="https://github.com/user-attachments/assets/5bfe0c95-463b-4a38-8f58-f456ba124e1d" />

### Estrutura do Projeto

O projeto segue princípios de **Clean Architecture** com uma clara separação de responsabilidades organizada em quatro camadas principais:

#### Organização das Camadas

```
src/
├── cafedebug-backend.api/           # API Layer (Apresentação)
│   ├── Controllers/                 # Endpoints da API e tratamento de requisições
│   ├── Filters/                     # Filtros personalizados e middlewares
│   └── Program.cs                   # Ponto de entrada e configuração da aplicação
│
├── cafedebug.backend.application/   # Application Layer
│   ├── Accounts/                    # Casos de uso relacionados a contas
│   ├── Audience/                    # Casos de uso relacionados a audiência
│   ├── Banners/                     # Casos de uso de gerenciamento de banners
│   ├── Content/                     # Casos de uso relacionados a conteúdo
│   ├── Media/                       # Casos de uso de manipulação de mídia
│   ├── Podcasts/                    # Casos de uso de gerenciamento de podcasts
│   └── Common/                      # Lógica de aplicação compartilhada (DTOs, validadores, mapeadores)
│
├── cafedebug-backend.domain/        # Domain Layer (Lógica de Negócio)
│   ├── Accounts/                    # Entidades de conta e regras de negócio
│   ├── Audience/                    # Entidades de audiência e regras de negócio
│   ├── Banners/                     # Entidades de banner e regras de negócio
│   ├── Messages/                    # Eventos de domínio e mensagens
│   ├── Podcasts/                    # Entidades de podcast e regras de negócio
│   └── Shared/                      # Classes base e lógica de domínio compartilhada
│
└── cafedebug-backend.infrastructure/# Infrastructure Layer
    ├── Database/                    # Entity Framework Core DbContext e migrações
    ├── Repositories/                # Implementações de acesso a dados
    ├── Services/                    # Integrações com serviços externos (S3, etc)
    └── Configuration/               # Configuração e setup da infraestrutura
```

#### Responsabilidades das Camadas

- **API Layer** (`cafedebug-backend.api`): Gerencia requisições/respostas HTTP, roteamento e validação de requisições
- **Application Layer** (`cafedebug.backend.application`): Implementa casos de uso, DTOs e lógica de aplicação
- **Domain Layer** (`cafedebug-backend.domain`): Contém entidades de negócio, objetos de valor e regras de domínio
- **Infrastructure Layer** (`cafedebug-backend.infrastructure`): Gerencia acesso a banco de dados, APIs externas e persistência

#### Organização Baseada em Funcionalidades

Cada funcionalidade (Accounts, Banners, Podcasts, etc.) é organizada consistentemente em todas as camadas:
- **Domain**: Definições de entidades e regras de negócio
- **Application**: Casos de uso e DTOs
- **API**: Controllers e endpoints

Esta estrutura permite fácil adição de novas funcionalidades e mantém limites claros entre as camadas.

## Como contribuir 🤝

Confira o guia de contribuição em [CONTRIBUTING-pt-BR.md](./docs/CONTRIBUTING-pt-BR.md)
