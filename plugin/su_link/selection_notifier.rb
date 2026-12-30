module SketchupLink
  # Sends the currently selected Panel or PanelContainer to the C# server
  # (POST /api/sketchup/selection) so the WebUI highlights it in the tree.
  #
  # SelectionObserver fires on the main thread and often emits onSelectionCleared
  # immediately before onSelectionBulkChange on a single click. A short debounce timer
  # collapses those bursts; a worker thread performs the HTTP request off the UI thread.
  module SelectionNotifier
    URL = URI('http://127.0.0.1:43126/api/sketchup/selection')
    DEBOUNCE_SECONDS = 0.05

    @outbox = Queue.new
    @worker = nil
    @timer_id = nil
    @last_payload = nil
    @server_unavailable = false

    class << self
      # ---- main thread ---------------------------------------------------------------

      def schedule
        UI.stop_timer(@timer_id) if @timer_id
        @timer_id = UI.start_timer(DEBOUNCE_SECONDS, false) do
          @timer_id = nil
          notify(Sketchup.active_model)
        end
      end

      def notify(model = Sketchup.active_model)
        return unless model

        payload = payload_for(model)
        return if payload == @last_payload

        @last_payload = payload
        start_worker
        @outbox << payload
      rescue StandardError => error
        puts "SketchUp Link: could not prepare selection update: #{error.class}: #{error.message}"
      end

      private

      FACE_ID_PATTERN = /\A(.+):face:([1-6])\z/.freeze
      HOLE_ID_PATTERN = /\A(.+):hole:(\d+)\z/.freeze
      SHAPE_ID_PATTERN = /\A(.+):shape:(\d+)\z/.freeze

      def payload_for(model)
        resolved = selected_entry(model)
        return { object_id: nil, project_id: nil } unless resolved

        {
          object_id: resolved[:id],
          project_id: resolved[:owner] ? ProjectSync.project_of(resolved[:owner], model) : nil
        }
      end

      # Resolves the selected SketchUp entity purely by its SketchupLink ID attribute
      # (or, when the entity itself has no ID, by the nearest parent group in active_path).
      def selected_entry(model)
        selection = model.selection
        return nil if selection.nil? || selection.empty?

        registry = SketchupLink.object_registry

        # 1. Directly selected group with an explicit ID (PanelContainer, Panel, Drilling,
        #    Hole, Cutout, or Cutout Shape).
        selection.each do |entity|
          next unless entity.is_a?(Sketchup::Group) && entity.valid?

          resolved = resolve_entity(entity, registry)
          return resolved if resolved
        end

        # 2. Directly selected non-group entities carrying an explicit ID (e.g. Panel faces
        #    tagged with "<panel_id>:face:<1..6>"). If all tagged entities share one ID,
        #    report it; otherwise fall back to the enclosing parent group.
        tagged_entries = selection.each_with_object([]) do |entity, result|
          next if entity.is_a?(Sketchup::Group)

          resolved = resolve_entity(entity, registry)
          result << resolved if resolved
        end
        unique_entries = tagged_entries.uniq { |entry| entry[:id] }
        return unique_entries.first if unique_entries.length == 1

        # 3. Parent fallback: nearest ancestor group in active_path that carries an ID.
        active_path = model.respond_to?(:active_path) ? model.active_path : nil
        if active_path
          active_path.reverse_each do |entity|
            next unless entity.is_a?(Sketchup::Group) && entity.valid?

            resolved = resolve_entity(entity, registry)
            return resolved if resolved
          end
        end

        nil
      end

      def resolve_entity(entity, registry)
        return nil unless entity && entity.valid?
        return nil if entity.get_attribute(DICT_NAME, 'axes_helper') == true

        id = entity.get_attribute(DICT_NAME, 'id')
        return resolve_id(id, registry) if id

        legacy_id = entity.get_attribute(DICT_NAME, 'hole_id') ||
                    entity.get_attribute(DICT_NAME, 'shape_id') ||
                    entity.get_attribute(DICT_NAME, 'drilling_id') ||
                    entity.get_attribute(DICT_NAME, 'cutout_id')
        resolve_id(legacy_id, registry) if legacy_id
      end

      def resolve_id(id, registry)
        return nil unless id.is_a?(String) && !id.empty?

        if (face_match = FACE_ID_PATTERN.match(id))
          panel = registry.find(face_match[1])
          return { id: id, owner: panel } if panel.is_a?(Panel)
          return nil
        end

        if (hole_match = HOLE_ID_PATTERN.match(id))
          drilling = registry.find_drilling(hole_match[1])
          return { id: id, owner: drilling.panel } if drilling&.panel
          return nil
        end

        if (shape_match = SHAPE_ID_PATTERN.match(id))
          cutout = registry.find_cutout(shape_match[1])
          return { id: id, owner: cutout.panel } if cutout&.panel
          return nil
        end

        if (object = registry.find(id))
          return { id: object.id, owner: object }
        end

        if (drilling = registry.find_drilling(id))
          return { id: drilling.id, owner: drilling.panel } if drilling.panel
        end

        if (cutout = registry.find_cutout(id))
          return { id: cutout.id, owner: cutout.panel } if cutout.panel
        end

        nil
      end

      # ---- worker thread -------------------------------------------------------------

      def start_worker
        return if @worker&.alive?

        @worker = Thread.new do
          Thread.current.name = 'SketchupLink selection' if Thread.current.respond_to?(:name=)
          worker_loop
        end
      end

      def worker_loop
        loop do
          payload = @outbox.pop
          begin
            loop { payload = @outbox.pop(true) }
          rescue ThreadError
            nil
          end
          post(payload)
        end
      rescue StandardError => error
        puts "SketchUp Link: selection worker stopped: #{error.class}: #{error.message}"
      end

      def post(payload)
        http = Net::HTTP.new(URL.host, URL.port)
        http.open_timeout = 0.5
        http.read_timeout = 2
        request = Net::HTTP::Post.new(URL.path, 'Content-Type' => 'application/json')
        request.body = JSON.generate(payload)
        response = http.request(request)
        @server_unavailable = false
        unless response.is_a?(Net::HTTPSuccess)
          puts "SketchUp Link: selection update rejected: #{response.code} #{response.body}"
        end
      rescue StandardError => error
        @last_payload = nil
        unless @server_unavailable
          puts "SketchUp Link: could not send selection update: #{error.message}"
          @server_unavailable = true
        end
      end
    end
  end
end
