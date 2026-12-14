-- 0001: schema inicial (SQL Server 2022+). Dinheiro em centavos (bigint); tempo em datetimeoffset (UTC).
-- Lotes separados por GO (o MigrationRunner divide e aplica tudo numa transação).

create table niche (
  id int identity primary key,
  slug nvarchar(100) not null unique,
  name nvarchar(200) not null
);

create table product (
  id bigint identity primary key,
  marketplace nvarchar(20) not null check (marketplace in ('manual','shopee','amazon')),
  external_id nvarchar(200) not null,
  variant_id nvarchar(200) null,
  -- variant_id nulo conta como valor para unicidade
  variant_key as isnull(variant_id, N'') persisted,
  title nvarchar(500) not null,
  canonical_url nvarchar(2000) not null,
  manual_affiliate_url nvarchar(2000) null,
  image_url nvarchar(2000) null,
  niche_id int null references niche(id),
  source nvarchar(10) not null check (source in ('api','manual')),
  is_active bit not null default 1,
  created_at datetimeoffset not null default sysdatetimeoffset(),
  constraint manual_needs_link check (source <> 'manual' or manual_affiliate_url is not null)
);
create unique index ux_product_identity on product (marketplace, external_id, variant_key);

-- Observações brutas, particionadas por mês. RANGE RIGHT: cada fronteira é o 1º instante do mês (UTC).
-- Fronteiras futuras são criadas pelo Worker (ensure_price_partitions).
create partition function pf_month (datetimeoffset) as range right for values ();
create partition scheme ps_month as partition pf_month all to ([PRIMARY]);

create table price_observation (
  product_id bigint not null references product(id),
  observed_at datetimeoffset not null,
  price_cents bigint not null check (price_cents > 0),
  list_price_cents bigint null check (list_price_cents is null or list_price_cents > 0),
  in_stock bit not null,
  source nvarchar(20) not null,
  constraint pk_price_observation primary key (product_id, observed_at)
) on ps_month (observed_at);
GO

create procedure ensure_price_partitions @months_ahead int as
begin
  set nocount on;
  declare @m datetimeoffset = todatetimeoffset(datefromparts(year(sysutcdatetime()), month(sysutcdatetime()), 1), 0);
  declare @i int = 0;
  while @i <= @months_ahead
  begin
    if not exists (
      select 1 from sys.partition_range_values v
      join sys.partition_functions f on f.function_id = v.function_id
      where f.name = 'pf_month' and cast(v.value as datetimeoffset) = @m)
    begin
      alter partition scheme ps_month next used [PRIMARY];
      alter partition function pf_month() split range (@m);
    end
    set @m = dateadd(month, 1, @m);
    set @i += 1;
  end
end
GO

exec ensure_price_partitions 2;

-- Um ponto por produto por dia local: base da mediana (evita viés de frequência de coleta).
create table price_daily (
  product_id bigint not null references product(id),
  day date not null,
  min_price_cents bigint not null,
  close_price_cents bigint not null,
  samples int not null,
  constraint pk_price_daily primary key (product_id, day)
);

create table deal_rule (
  id int identity primary key,
  niche_id int null references niche(id),
  niche_key as isnull(niche_id, 0) persisted,
  min_discount_pct decimal(5,2) not null,
  reference_window_days int not null,
  exclude_recent_days int not null,
  min_history_days int not null,
  inflation_threshold_pct decimal(5,2) not null,
  inflation_policy nvarchar(20) not null check (inflation_policy in ('flag_only','reject')),
  is_active bit not null default 1
);
-- No máximo uma regra ativa por nicho (e uma padrão).
create unique index ux_deal_rule_niche on deal_rule (niche_key) where is_active = 1;

insert into deal_rule (niche_id, min_discount_pct, reference_window_days, exclude_recent_days,
                       min_history_days, inflation_threshold_pct, inflation_policy)
values (null, 15, 90, 14, 21, 20, 'flag_only');

create table deal_candidate (
  id bigint identity primary key,
  product_id bigint not null references product(id),
  rule_id int not null references deal_rule(id),
  rule_snapshot nvarchar(max) not null check (isjson(rule_snapshot) = 1),
  detected_at datetimeoffset not null default sysdatetimeoffset(),
  current_price_cents bigint not null,
  reference_price_cents bigint null,
  median30_cents bigint null,
  median90_cents bigint null,
  min90_cents bigint null,
  real_discount_pct decimal(6,2) null,
  claimed_discount_pct decimal(6,2) null,
  inflation_detected bit not null,
  lowest_in90_days bit not null,
  status nvarchar(20) not null check (status in ('accepted','rejected','drafted','expired')),
  rejection_reason nvarchar(30) null check (rejection_reason in ('out_of_stock','insufficient_history','inflated','below_threshold'))
);
create index ix_deal_candidate_product on deal_candidate (product_id, detected_at desc);

create table channel (
  id int identity primary key,
  platform nvarchar(20) not null check (platform in ('telegram','whatsapp_manual')),
  name nvarchar(200) not null,
  external_chat_id nvarchar(100) null,
  sub_id_code nvarchar(32) not null unique,
  max_posts_per_hour int not null default 4,
  is_active bit not null default 1,
  constraint telegram_needs_chat check (platform <> 'telegram' or external_chat_id is not null)
);

create table post (
  id bigint identity primary key,
  deal_candidate_id bigint not null references deal_candidate(id),
  channel_id int not null references channel(id),
  status nvarchar(20) not null check (status in
    ('draft','pending_approval','approved','rejected','published','failed','expired')),
  hook_text nvarchar(1000) not null,
  body_text nvarchar(4000) not null,
  llm_model nvarchar(100) null,
  prompt_version nvarchar(50) null,
  price_at_approval_cents bigint null,
  approved_by nvarchar(100) null,
  approved_at datetimeoffset null,
  rejected_reason nvarchar(500) null,
  published_at datetimeoffset null,
  external_message_id nvarchar(100) null,
  last_error nvarchar(1000) null,
  created_at datetimeoffset not null default sysdatetimeoffset(),
  constraint ux_post_candidate_channel unique (deal_candidate_id, channel_id)
);
create index ix_post_status on post (status);
create index ix_post_channel_published on post (channel_id, published_at);

create table affiliate_link (
  id bigint identity primary key,
  post_id bigint not null unique references post(id),
  short_code nvarchar(16) not null unique,
  target_url nvarchar(2000) not null,
  sub_ids nvarchar(400) not null check (isjson(sub_ids) = 1), -- array JSON (coleção primitiva do EF)
  created_at datetimeoffset not null default sysdatetimeoffset()
);

create table click (
  id bigint identity primary key,
  affiliate_link_id bigint not null references affiliate_link(id),
  clicked_at datetimeoffset not null default sysdatetimeoffset(),
  visitor_hash char(64) null,
  is_probable_bot bit not null default 0
);
create index ix_click_link_time on click (affiliate_link_id, clicked_at);

create table channel_snapshot (
  channel_id int not null references channel(id),
  captured_at datetimeoffset not null,
  member_count int not null,
  constraint pk_channel_snapshot primary key (channel_id, captured_at)
);

create table outbox_message (
  id bigint identity primary key,
  post_id bigint not null unique references post(id),
  not_before datetimeoffset not null,
  attempts int not null default 0,
  last_error nvarchar(1000) null,
  locked_until datetimeoffset null,
  done_at datetimeoffset null
);
create index ix_outbox_pending on outbox_message (not_before) where done_at is null;
